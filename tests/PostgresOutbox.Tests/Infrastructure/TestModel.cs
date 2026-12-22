using Microsoft.EntityFrameworkCore;

namespace PostgresOutbox.Tests.Infrastructure;

public sealed class Order
{
    public required Guid Id { get; init; }

    public required string Customer { get; init; }
}

public sealed record OrderPlaced(
    Guid OrderId,
    string Customer,
    Guid EventId,
    DateTimeOffset OccurredAt) : IIntegrationEvent;

public sealed record OrderCancelled(Guid EventId, DateTimeOffset OccurredAt) : IIntegrationEvent;

public sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddOutbox();
}

/// <summary>What the subscribers received and how the test wants them to behave.</summary>
public sealed class Subscribers
{
    private readonly List<(string Handler, IIntegrationEvent Event)> _received = [];

    /// <summary>Runs inside <see cref="FragileHandler"/>; throw from it to fail the delivery.</summary>
    public Func<OrderPlaced, CancellationToken, Task> OnFragile { get; set; } = (_, _) => Task.CompletedTask;

    public IReadOnlyList<(string Handler, IIntegrationEvent Event)> Received
    {
        get
        {
            lock (_received)
            {
                return [.. _received];
            }
        }
    }

    public int CountOf(string handler) => Received.Count(entry => entry.Handler == handler);

    public void Record(string handler, IIntegrationEvent integrationEvent)
    {
        lock (_received)
        {
            _received.Add((handler, integrationEvent));
        }
    }
}

public sealed class SteadyHandler(Subscribers subscribers) : IIntegrationEventHandler<OrderPlaced>
{
    public Task HandleAsync(OrderPlaced integrationEvent, CancellationToken cancellationToken)
    {
        subscribers.Record(nameof(SteadyHandler), integrationEvent);
        return Task.CompletedTask;
    }
}

public sealed class FragileHandler(Subscribers subscribers) : IIntegrationEventHandler<OrderPlaced>
{
    public async Task HandleAsync(OrderPlaced integrationEvent, CancellationToken cancellationToken)
    {
        await subscribers.OnFragile(integrationEvent, cancellationToken);
        subscribers.Record(nameof(FragileHandler), integrationEvent);
    }
}

public sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
