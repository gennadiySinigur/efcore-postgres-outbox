namespace PostgresOutbox;

/// <summary>A fact other parts of the system get to know about after the transaction commits.</summary>
/// <remarks>
/// Delivery is <b>at least once</b>, so a subscriber may see the same event again and must
/// deduplicate by <see cref="EventId"/>.
/// </remarks>
public interface IIntegrationEvent
{
    /// <summary>Unique identifier of the event and the deduplication key for subscribers.</summary>
    /// <remarks>Prefer <see cref="Guid.CreateVersion7()"/>: it is the primary key of the outbox row.</remarks>
    Guid EventId { get; }

    /// <summary>The moment the event occurred, in UTC. Older events are delivered first.</summary>
    DateTimeOffset OccurredAt { get; }
}
