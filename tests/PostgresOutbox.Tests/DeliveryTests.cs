using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using PostgresOutbox.Tests.Infrastructure;

namespace PostgresOutbox.Tests;

public class DeliveryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task DispatchBatch_DeliversEventToEverySubscriber_ExactlyOnceWhenNothingFails()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        var placed = await app.PlaceOrderAsync();

        (await app.DispatchAsync()).ShouldBe(new OutboxDispatchResult { Read = 1, Delivered = 1 });
        (await app.DispatchAsync()).Read.ShouldBe(0);

        app.Subscribers.Received.ShouldBe(
            [(nameof(SteadyHandler), placed), (nameof(FragileHandler), placed)]);
        (await app.RowAsync(placed.EventId)).ProcessedAt.ShouldBe(TestApp.Noon);
    }

    [Fact]
    public async Task DispatchBatch_DeliversOlderEventsFirst()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        var newer = await app.PlaceOrderAsync("newer");
        var older = await app.PlaceOrderAsync("older", TimeSpan.FromHours(-1));

        await app.DispatchAsync();

        app.Subscribers.Received
            .Where(entry => entry.Handler == nameof(SteadyHandler))
            .Select(entry => entry.Event)
            .ShouldBe([older, newer]);
    }

    [Fact]
    public async Task DispatchBatch_CountsEventWithoutSubscribers_AsDelivered()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        await app.WithDbAsync(db =>
        {
            db.Enqueue(new OrderCancelled(Guid.CreateVersion7(), TestApp.Noon));
            return db.SaveChangesAsync(TestApp.Token);
        });

        (await app.DispatchAsync())
            .ShouldBe(new OutboxDispatchResult { Read = 1, Delivered = 1, Unhandled = 1 });
    }

    [Fact]
    public async Task DispatchBatch_DoesNothing_WhileAnotherInstanceHoldsTheLock()
    {
        var database = postgres.NewDatabase();
        await using var app = await TestApp.CreateAsync(database);
        await app.PlaceOrderAsync();

        await using (var neighbour = new NpgsqlConnection(database))
        {
            await neighbour.OpenAsync(TestApp.Token);
            await using var command = neighbour.CreateCommand();
            command.CommandText = $"SELECT pg_advisory_lock({new OutboxOptions().AdvisoryLockKey})";
            await command.ExecuteNonQueryAsync(TestApp.Token);

            (await app.DispatchAsync()).ShouldBe(default);
            app.Subscribers.Received.ShouldBeEmpty();
        }

        // The neighbour died without unlocking: Postgres released the lock with its session.
        await WaitUntilAsync(async () => (await app.DispatchAsync()).Delivered == 1);
    }

    [Fact]
    public async Task TwoInstances_DeliverEveryMessageOnce_WhenTheyRunSideBySide()
    {
        var database = postgres.NewDatabase();
        await using var first = await TestApp.CreateAsync(database, options => options.BatchSize = 5);
        await using var second = await TestApp.CreateAsync(database, options => options.BatchSize = 5);

        var placed = new List<Guid>();
        for (var i = 0; i < 40; i++)
        {
            placed.Add((await first.PlaceOrderAsync()).EventId);
        }

        async Task RunAsync(TestApp app)
        {
            while ((await app.RowsAsync()).Any(row => row.ProcessedAt is null))
            {
                await app.DispatchAsync();
            }
        }

        await Task.WhenAll(RunAsync(first), RunAsync(second));

        first.Subscribers.Received.Concat(second.Subscribers.Received)
            .Where(entry => entry.Handler == nameof(SteadyHandler))
            .Select(entry => entry.Event.EventId)
            .ShouldBe(placed, ignoreOrder: true);
    }

    [Fact]
    public async Task BackgroundService_DrainsBacklog_WithinOnePollInterval()
    {
        // Five batches: without draining they would take five ticks, fifteen seconds.
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase(), options =>
        {
            options.BatchSize = 2;
            options.PollInterval = TimeSpan.FromSeconds(3);
        });
        for (var i = 0; i < 9; i++)
        {
            await app.PlaceOrderAsync();
        }

        await app.Host.StartAsync(TestApp.Token);
        await WaitUntilAsync(() => Task.FromResult(app.Subscribers.CountOf(nameof(SteadyHandler)) >= 1));
        await Task.Delay(TimeSpan.FromSeconds(1.5), TestApp.Token);

        app.Subscribers.CountOf(nameof(SteadyHandler)).ShouldBe(9);
        await app.Host.StopAsync(TestApp.Token);
    }

    [Fact]
    public async Task BackgroundService_DeliversNothing_WhenDispatcherIsSwitchedOff()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase(), options =>
        {
            options.RunDispatcher = false;
            options.PollInterval = TimeSpan.FromMilliseconds(50);
        });
        await app.PlaceOrderAsync();

        await app.Host.StartAsync(TestApp.Token);
        await Task.Delay(500, TestApp.Token);
        await app.Host.StopAsync(TestApp.Token);

        app.Subscribers.Received.ShouldBeEmpty();
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!await condition())
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline);
            await Task.Delay(50, TestApp.Token);
        }
    }
}
