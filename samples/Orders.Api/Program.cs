using Microsoft.EntityFrameworkCore;
using Orders.Api;
using PostgresOutbox;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<OrdersDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Orders")));
builder.Services.AddPostgresOutbox<OrdersDbContext>(options =>
    options.PollInterval = TimeSpan.FromSeconds(1));
builder.Services.AddIntegrationEventHandler<OrderPlaced, ShipOrder>();

var app = builder.Build();

// Enough for a sample. A real application uses migrations: the outbox table is part of the model.
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.EnsureCreatedAsync();
}

app.MapPost("/orders", async (PlaceOrder request, OrdersDbContext db, CancellationToken cancellationToken) =>
{
    var order = new Order { Id = Guid.CreateVersion7(), Customer = request.Customer };

    db.Orders.Add(order);
    db.Enqueue(new OrderPlaced(order.Id, Guid.CreateVersion7(), DateTimeOffset.UtcNow));
    await db.SaveChangesAsync(cancellationToken); // the order and the event, or neither

    return Results.Created($"/orders/{order.Id}", order);
});

app.MapGet("/shipments", (OrdersDbContext db) => db.Shipments.AsNoTracking().ToListAsync());

app.MapGet("/dead-letters", (IDeadLetters deadLetters, CancellationToken cancellationToken) =>
    deadLetters.ReadAsync(cancellationToken: cancellationToken));

app.Run();

internal sealed record PlaceOrder(string Customer);
