using PostgresOutbox.Tests.Infrastructure;

namespace PostgresOutbox.Tests;

public class CleanupTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    [Fact]
    public async Task Cleanup_RemovesOldDeliveredMessages_InBatches_AndKeepsRecentOnes()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase(), options =>
        {
            options.Retention = Retention;
            options.BatchSize = 2;
        });
        for (var i = 0; i < 5; i++)
        {
            await app.PlaceOrderAsync();
        }

        while ((await app.DispatchAsync()).Read > 0)
        {
        }

        app.Time.Advance(Retention);
        var recent = await app.PlaceOrderAsync();
        (await app.DispatchAsync()).Removed.ShouldBe(0);

        app.Time.Advance(TimeSpan.FromDays(1));
        (await app.DispatchAsync()).Removed.ShouldBe(5);
        (await app.RowsAsync()).ShouldHaveSingleItem().Id.ShouldBe(recent.EventId);
    }

    [Fact]
    public async Task Cleanup_RunsOnceADay()
    {
        await using var app = await TestApp.CreateAsync(
            postgres.NewDatabase(), options => options.Retention = TimeSpan.FromHours(1));
        await app.PlaceOrderAsync();
        await app.DispatchAsync();

        app.Time.Advance(TimeSpan.FromHours(23));
        (await app.DispatchAsync()).Removed.ShouldBe(0);

        app.Time.Advance(TimeSpan.FromHours(1));
        (await app.DispatchAsync()).Removed.ShouldBe(1);
    }

    [Fact]
    public async Task Cleanup_NeverTouchesDeadMessages()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase(), options =>
        {
            options.Retention = Retention;
            options.MaxAttempts = 1;
        });
        app.Subscribers.OnFragile = (_, _) => throw new InvalidOperationException("unavailable");
        var dead = await app.PlaceOrderAsync();
        (await app.DispatchAsync()).Dead.ShouldBe(1);

        app.Time.Advance(TimeSpan.FromDays(365));
        (await app.DispatchAsync()).Removed.ShouldBe(0);
        (await app.RowsAsync()).ShouldHaveSingleItem().Id.ShouldBe(dead.EventId);
    }

    [Fact]
    public async Task Cleanup_KeepsEverything_WhenRetentionIsZero()
    {
        await using var app = await TestApp.CreateAsync(
            postgres.NewDatabase(), options => options.Retention = TimeSpan.Zero);
        await app.PlaceOrderAsync();
        await app.DispatchAsync();

        app.Time.Advance(TimeSpan.FromDays(3650));
        (await app.DispatchAsync()).Removed.ShouldBe(0);
        (await app.RowsAsync()).Count.ShouldBe(1);
    }
}
