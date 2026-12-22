using System.Text.Json;

namespace PostgresOutbox.Internal;

/// <summary>A row of the outbox table. State changes go through <c>ExecuteUpdate</c>.</summary>
internal sealed class OutboxMessage
{
    public required Guid Id { get; init; }

    public required string EventType { get; init; }

    public required string Payload { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>Filled by the database.</summary>
    public DateTimeOffset EnqueuedAt { get; init; }

    /// <summary>
    /// <see langword="null"/> means "due now". The delay is stored here and not in the memory of the
    /// dispatcher, so a restart in the middle of an incident does not cancel it.
    /// </summary>
    public DateTimeOffset? NextAttemptAt { get; init; }

    public DateTimeOffset? ProcessedAt { get; init; }

    public DateTimeOffset? DeadAt { get; init; }

    public int Attempts { get; init; }

    public string? Error { get; init; }

    public static OutboxMessage From(IIntegrationEvent integrationEvent)
    {
        var type = integrationEvent.GetType();

        return new OutboxMessage
        {
            Id = integrationEvent.EventId,

            // No assembly version: a message written by 1.4 must be readable by 1.5.
            EventType = $"{type.FullName}, {type.Assembly.GetName().Name}",
            Payload = JsonSerializer.Serialize(integrationEvent, type),
            OccurredAt = integrationEvent.OccurredAt.ToUniversalTime(),
        };
    }

    /// <summary>Returns <see langword="null"/> if the event class was renamed or removed.</summary>
    public Type? ResolveEventType() =>
        Type.GetType(EventType, throwOnError: false) is { } type
        && type.IsAssignableTo(typeof(IIntegrationEvent))
            ? type
            : null;

    public IIntegrationEvent Deserialize(Type type) =>
        (IIntegrationEvent?)JsonSerializer.Deserialize(Payload, type)
        ?? throw new JsonException($"The payload of outbox message {Id} is null.");
}
