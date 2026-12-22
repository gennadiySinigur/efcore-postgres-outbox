using Microsoft.EntityFrameworkCore;
using PostgresOutbox.Tests.Infrastructure;

namespace PostgresOutbox.Tests;

/// <summary>The point of the pattern: the event and the business change commit together or not at all.</summary>
public class EnqueueTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Enqueue_LeavesNoMessage_WhenBusinessChangeFails()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        var existing = await app.PlaceOrderAsync();

        await Should.ThrowAsync<DbUpdateException>(() => app.WithDbAsync(db =>
        {
            db.Orders.Add(new Order { Id = existing.OrderId, Customer = "Duplicate key" });
            db.Enqueue(new OrderCancelled(Guid.CreateVersion7(), TestApp.Noon));
            return db.SaveChangesAsync(TestApp.Token);
        }));

        (await app.RowsAsync()).ShouldHaveSingleItem().Id.ShouldBe(existing.EventId);
    }

    [Fact]
    public async Task Enqueue_LeavesNoMessage_WhenSurroundingTransactionIsRolledBack()
    {
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());

        await app.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(TestApp.Token);
            db.Orders.Add(new Order { Id = Guid.CreateVersion7(), Customer = "Acme" });
            db.Enqueue(new OrderCancelled(Guid.CreateVersion7(), TestApp.Noon));
            var written = await db.SaveChangesAsync(TestApp.Token);
            await transaction.RollbackAsync(TestApp.Token);
            return written;
        });

        (await app.RowsAsync()).ShouldBeEmpty();
        (await app.WithDbAsync(db => db.Orders.CountAsync(TestApp.Token))).ShouldBe(0);
    }

    [Fact]
    public async Task Enqueue_AcceptsLocalTime()
    {
        // Npgsql refuses to write a DateTimeOffset with a non-zero offset into timestamptz.
        await using var app = await TestApp.CreateAsync(postgres.NewDatabase());
        var local = new DateTimeOffset(2026, 1, 1, 14, 0, 0, TimeSpan.FromHours(2));

        await app.WithDbAsync(db =>
        {
            db.Enqueue(new OrderCancelled(Guid.CreateVersion7(), local));
            return db.SaveChangesAsync(TestApp.Token);
        });

        (await app.RowsAsync()).ShouldHaveSingleItem().OccurredAt.ShouldBe(local);
    }
}
