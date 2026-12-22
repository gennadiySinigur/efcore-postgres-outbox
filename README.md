# EF Core Postgres Outbox

[![CI](https://github.com/gennadiySinigur/efcore-postgres-outbox/actions/workflows/ci.yml/badge.svg)](https://github.com/gennadiySinigur/efcore-postgres-outbox/actions/workflows/ci.yml)

A transactional outbox for EF Core and PostgreSQL. It needs no message broker, no job scheduler and no base class for your `DbContext`.

## The problem

```csharp
await db.SaveChangesAsync();
await bus.PublishAsync(new OrderPlaced(order.Id)); // the process dies here
```

The order is saved and nobody ever hears about it. Swapping the two lines gives the opposite bug: an event about an order that does not exist.

An outbox writes the event to a table **in the same transaction** as the order. A background dispatcher then delivers it and retries until it succeeds.

## Usage

Add the table to your model. It becomes part of your own migrations:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddOutbox();
```

Register the dispatcher and the subscribers:

```csharp
builder.Services.AddPostgresOutbox<OrdersDbContext>();
builder.Services.AddIntegrationEventHandler<OrderPlaced, ShipOrder>();
```

Enqueue the event next to the change it describes:

```csharp
public sealed record OrderPlaced(Guid OrderId, Guid EventId, DateTimeOffset OccurredAt) : IIntegrationEvent;

db.Orders.Add(order);
db.Enqueue(new OrderPlaced(order.Id, Guid.CreateVersion7(), DateTimeOffset.UtcNow));
await db.SaveChangesAsync(); // both rows or neither
```

## Run the sample

Requires the .NET 10 SDK and Docker.

```bash
docker compose up -d
dotnet run --project samples/Orders.Api --urls http://localhost:5080

curl -X POST localhost:5080/orders -H "content-type: application/json" -d '{"customer":"Acme"}'
curl localhost:5080/shipments   # created by the subscriber about a second later
```

## Guarantees

- **At least once.** An event may arrive twice, so subscribers must be idempotent. `EventId` is the deduplication key; [`ShipOrder`](samples/Orders.Api/ShipOrder.cs) shows one way to use it.
- **Retries with backoff.** 2, 4, 8... seconds up to a ceiling. The schedule is stored in the row, so a restart does not reset it.
- **Dead letters.** After `MaxAttempts` a message is set aside with its last error. `IDeadLetters` lists such messages and puts them back.
- **One bad message does not block the others.** Timeouts, very long error texts and characters Postgres cannot store all count as ordinary failed attempts, and each case has a test.
- **One dispatcher at a time.** Any number of instances can run; a Postgres advisory lock picks the one that works.

## Design decisions

| Decision | Reason | Price |
| --- | --- | --- |
| Session advisory lock instead of `FOR UPDATE SKIP LOCKED` | Row locks need a transaction held open while subscribers call the outside world. A session lock does not, and Postgres releases it if the process dies | Messages are delivered one by one across the whole cluster |
| Polling instead of `LISTEN/NOTIFY` | One mechanism that also covers retries and restarts | Up to `PollInterval` of delay when the outbox is empty; full batches are drained without pauses |
| The retry unit is the message, not the message and subscriber pair | One row per event and a simple schema | When one subscriber fails, the others get the event again |
| Subscribers are registered one by one, without assembly scanning | The list of subscribers can be read in one place | One line of code per subscriber |
| Partial indexes for pending and dead rows | Polling does not get slower as delivered history grows | Two indexes to maintain |

## Options

| Option | Default | Meaning |
| --- | --- | --- |
| `RunDispatcher` | `true` | Switch off on instances that only write |
| `PollInterval` | 5 s | Pause between polls |
| `BatchSize` | 100 | Messages read per pass |
| `MaxAttempts` | 10 | Attempts before a message is dead |
| `MaxRetryDelay` | 1 h | Ceiling of the backoff |
| `Retention` | 30 days | How long delivered messages are kept; dead ones always stay |
| `AdvisoryLockKey` | constant | Change if two applications share one database |

## Limitations

- Order is best effort: older events go first, but a failed message is overtaken by the ones behind it.
- A subscriber that never returns holds up delivery, so give outgoing calls a timeout.
- The event type is stored as its .NET name. After renaming a class, undelivered messages of the old type become dead letters.
- The lock belongs to a database session, so the dispatcher needs a direct connection or PgBouncer in session mode.
- Subscribers run in the same process. To reach other services, publish to a broker from a subscriber.

## Tests

```bash
dotnet test
```

The tests run against a real PostgreSQL started by Testcontainers, so Docker must be running. Nothing in the database layer is mocked.

## License

[MIT](LICENSE)
