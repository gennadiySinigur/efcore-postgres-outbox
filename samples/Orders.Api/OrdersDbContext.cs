using Microsoft.EntityFrameworkCore;
using PostgresOutbox;

namespace Orders.Api;

public sealed class Order
{
    public required Guid Id { get; init; }

    public required string Customer { get; init; }
}

/// <summary>The effect of the subscriber. The event id is the key, so it cannot happen twice.</summary>
public sealed class Shipment
{
    public required Guid EventId { get; init; }

    public required Guid OrderId { get; init; }
}

public sealed record OrderPlaced(Guid OrderId, Guid EventId, DateTimeOffset OccurredAt) : IIntegrationEvent;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Shipment> Shipments => Set<Shipment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shipment>().HasKey(shipment => shipment.EventId);
        modelBuilder.AddOutbox();
    }
}
