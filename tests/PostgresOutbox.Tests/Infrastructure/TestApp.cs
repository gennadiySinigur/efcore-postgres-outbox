using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PostgresOutbox.Internal;

namespace PostgresOutbox.Tests.Infrastructure;

/// <summary>An application assembled through the public API, with its own database and clock.</summary>
public sealed class TestApp : IAsyncDisposable
{
    public static readonly DateTimeOffset Noon = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private TestApp(IHost host, ManualTime time)
    {
        Host = host;
        Time = time;
    }

    public IHost Host { get; }

    public ManualTime Time { get; }

    public Subscribers Subscribers => Host.Services.GetRequiredService<Subscribers>();

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<TestApp> CreateAsync(
        string connectionString,
        Action<OutboxOptions>? configure = null)
    {
        var time = new ManualTime(Noon);
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(null);

        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton<Subscribers>();
        builder.Services.AddDbContext<TestDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddPostgresOutbox<TestDbContext>(configure);
        builder.Services.AddIntegrationEventHandler<OrderPlaced, SteadyHandler>();
        builder.Services.AddIntegrationEventHandler<OrderPlaced, FragileHandler>();

        var app = new TestApp(builder.Build(), time);
        await app.WithDbAsync(db => db.Database.EnsureCreatedAsync(Token));

        return app;
    }

    public async Task<T> WithDbAsync<T>(Func<TestDbContext, Task<T>> action)
    {
        await using var scope = Host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TestDbContext>());
    }

    public async Task<OrderPlaced> PlaceOrderAsync(string customer = "Acme", TimeSpan offset = default)
    {
        var placed = new OrderPlaced(
            Guid.CreateVersion7(), customer, Guid.CreateVersion7(), Time.GetUtcNow() + offset);

        await WithDbAsync(db =>
        {
            db.Orders.Add(new Order { Id = placed.OrderId, Customer = customer });
            db.Enqueue(placed);
            return db.SaveChangesAsync(Token);
        });

        return placed;
    }

    public Task<OutboxDispatchResult> DispatchAsync() =>
        Host.Services.GetRequiredService<IOutboxDispatcher>().DispatchBatchAsync(Token);

    internal Task<List<OutboxMessage>> RowsAsync() =>
        WithDbAsync(db => db.Set<OutboxMessage>().AsNoTracking().ToListAsync(Token));

    internal Task<OutboxMessage> RowAsync(Guid id) =>
        WithDbAsync(db => db.Set<OutboxMessage>().AsNoTracking().SingleAsync(row => row.Id == id, Token));

    public async ValueTask DisposeAsync()
    {
        if (Host is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync();
        }
    }
}
