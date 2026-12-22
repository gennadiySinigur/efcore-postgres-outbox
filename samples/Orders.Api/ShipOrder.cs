using Microsoft.EntityFrameworkCore;
using PostgresOutbox;

namespace Orders.Api;

public sealed class ShipOrder(OrdersDbContext db) : IIntegrationEventHandler<OrderPlaced>
{
    // ON CONFLICT DO NOTHING makes the subscriber idempotent: a redelivered event changes nothing.
    public Task HandleAsync(OrderPlaced integrationEvent, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "Shipments" ("EventId", "OrderId")
             VALUES ({integrationEvent.EventId}, {integrationEvent.OrderId})
             ON CONFLICT DO NOTHING
             """,
            cancellationToken);
}
