namespace PostgresOutbox;

/// <summary>Messages delivery was given up on: for an admin page or a maintenance command.</summary>
public interface IDeadLetters
{
    /// <summary>Reads dead messages page by page, ordered by identifier.</summary>
    /// <param name="after">The last identifier of the previous page, or <see langword="null"/>.</param>
    /// <param name="take">The page size.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The dead messages, without their payload.</returns>
    Task<IReadOnlyList<DeadLetter>> ReadAsync(
        Guid? after = null,
        int take = 50,
        CancellationToken cancellationToken = default);

    /// <summary>Returns a dead message to the outbox with a fresh attempt counter.</summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="false"/> if there is no dead message with this identifier.</returns>
    Task<bool> RequeueAsync(Guid messageId, CancellationToken cancellationToken = default);
}

/// <summary>A message delivery was given up on.</summary>
/// <param name="Id">The message identifier, equal to <see cref="IIntegrationEvent.EventId"/>.</param>
/// <param name="EventType">The event type name.</param>
/// <param name="OccurredAt">When the event occurred.</param>
/// <param name="DeadAt">When delivery was given up on.</param>
/// <param name="Attempts">Failed attempts. Zero if the event type no longer exists in the code.</param>
/// <param name="Error">The last error.</param>
public sealed record DeadLetter(
    Guid Id,
    string EventType,
    DateTimeOffset OccurredAt,
    DateTimeOffset DeadAt,
    int Attempts,
    string? Error);
