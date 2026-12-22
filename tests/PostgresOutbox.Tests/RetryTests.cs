using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PostgresOutbox.Internal;
using PostgresOutbox.Tests.Infrastructure;

namespace PostgresOutbox.Tests;

public class RetryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task FailedDelivery_IsRetried_WithGrowingDelayUpToTheCeiling()
    {
        await using var app = await TestApp.CreateAsync(
            postgres.NewDatabase(), options => options.MaxRetryDelay = TimeSpan.FromSeconds(5));
        app.Subscribers.OnFragile = (_, _) => throw new InvalidOperationException("unavailable");
        var placed = await app.PlaceOrderAsync();

        foreach (var (attempt, delay) in new[] { (1, 2), (2, 4), (3, 5), (4, 5) })
        {
            (await app.DispatchAsync()).ShouldBe(new OutboxDispatchResult { Read = 1, Failed = 1 });

            var row = await app.RowAsync(placed.EventId);
            row.Attempts.ShouldBe(attempt);
            row.Error.ShouldBe("InvalidOperationException: unavailable");
            row.NextAttemptAt.ShouldBe(app.Time.GetUtcNow() + TimeSpan.FromSeconds(delay));

            (await app.DispatchAsync()).Read.ShouldBe(0);
            app.Time.Advance(TimeSpan.FromSeconds(delay));
        }
    }

    [Fact]
    public async Task Retry_ReachesEverySubscriber_IncludingTheOneThatAlreadySucceeded()
    {
        // The declared price of at-least-once delivery, and the reason subscribers are idempotent.
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        app.Subscribers.OnFragile = (_, _) => throw new InvalidOperationException("unavailable");
        await app.PlaceOrderAsync();
        await app.DispatchAsync();

        app.Subscribers.OnFragile = (_, _) => Task.CompletedTask;
        app.Time.Advance(TimeSpan.FromSeconds(2));
        (await app.DispatchAsync()).Delivered.ShouldBe(1);

        app.Subscribers.CountOf(nameof(SteadyHandler)).ShouldBe(2);
        app.Subscribers.CountOf(nameof(FragileHandler)).ShouldBe(1);
    }

    public static TheoryData<string, Exception> UnpleasantFailures => new()
    {
        { "ordinary", new InvalidOperationException("unavailable") },
        { "timeout", new TaskCanceledException("HttpClient.Timeout elapsed") },
        { "very long", new InvalidOperationException(new string('x', 100_000)) },
        { "NUL character", new InvalidOperationException("bad\0byte") },
        { "split surrogate", new InvalidOperationException(string.Concat(Enumerable.Repeat("😀", 5_000))) },
    };

    [Theory]
    [MemberData(nameof(UnpleasantFailures), DisableDiscoveryEnumeration = true)]
    public async Task FailureOfOneMessage_DoesNotBlockTheNext(string name, Exception failure)
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        app.Subscribers.OnFragile = (placed, _) =>
            placed.Customer == name ? throw failure : Task.CompletedTask;
        var bad = await app.PlaceOrderAsync(name, TimeSpan.FromMinutes(-1));
        var good = await app.PlaceOrderAsync("good");

        (await app.DispatchAsync())
            .ShouldBe(new OutboxDispatchResult { Read = 2, Delivered = 1, Failed = 1 });

        (await app.RowAsync(good.EventId)).ProcessedAt.ShouldNotBeNull();
        (await app.RowAsync(bad.EventId)).Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task Shutdown_IsNotCountedAsFailedAttempt()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestApp.Token);
        app.Subscribers.OnFragile = async (_, cancellationToken) =>
        {
            await stopping.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
        };
        var placed = await app.PlaceOrderAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => app.Host.Services
            .GetRequiredService<IOutboxDispatcher>().DispatchBatchAsync(stopping.Token));

        (await app.RowAsync(placed.EventId)).Attempts.ShouldBe(0);

        // The lock was released on the way out, so the next instance starts at once.
        app.Subscribers.OnFragile = (_, _) => Task.CompletedTask;
        (await app.DispatchAsync()).Delivered.ShouldBe(1);
    }

    [Fact]
    public async Task ExhaustedMessage_IsDead_UntilSomebodyRequeuesIt()
    {
        await using var app = await TestApp.CreateAsync(
            postgres.NewDatabase(), options => options.MaxAttempts = 2);
        app.Subscribers.OnFragile = (_, _) => throw new InvalidOperationException("unavailable");
        var placed = await app.PlaceOrderAsync();

        (await app.DispatchAsync()).Failed.ShouldBe(1);
        app.Time.Advance(TimeSpan.FromSeconds(2));
        (await app.DispatchAsync()).Dead.ShouldBe(1);

        app.Time.Advance(TimeSpan.FromDays(365));
        (await app.DispatchAsync()).ShouldBe(default);

        await using var scope = app.Host.Services.CreateAsyncScope();
        var deadLetters = scope.ServiceProvider.GetRequiredService<IDeadLetters>();
        var letter = (await deadLetters.ReadAsync(cancellationToken: TestApp.Token)).ShouldHaveSingleItem();
        letter.Id.ShouldBe(placed.EventId);
        letter.Attempts.ShouldBe(2);
        letter.Error.ShouldBe("InvalidOperationException: unavailable");
        (await deadLetters.ReadAsync(after: letter.Id, cancellationToken: TestApp.Token)).ShouldBeEmpty();

        app.Subscribers.OnFragile = (_, _) => Task.CompletedTask;
        (await deadLetters.RequeueAsync(letter.Id, TestApp.Token)).ShouldBeTrue();
        (await deadLetters.RequeueAsync(letter.Id, TestApp.Token)).ShouldBeFalse();
        (await app.DispatchAsync()).Delivered.ShouldBe(1);
    }

    [Theory]
    [InlineData("Acme.Removed.OrderPlaced, Acme.Removed")]
    [InlineData("System.String, System.Private.CoreLib")]
    public async Task UnknownEventType_IsDeadAtOnce_WithoutAttempts(string eventType)
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        var id = Guid.CreateVersion7();
        await app.WithDbAsync(db =>
        {
            db.Add(new OutboxMessage { Id = id, EventType = eventType, Payload = "{}", OccurredAt = TestApp.Noon });
            return db.SaveChangesAsync(TestApp.Token);
        });

        (await app.DispatchAsync()).ShouldBe(new OutboxDispatchResult { Read = 1, Dead = 1 });

        var row = await app.RowAsync(id);
        row.DeadAt.ShouldBe(TestApp.Noon);
        row.Attempts.ShouldBe(0);
    }
}
