namespace PostgresOutbox;

/// <summary>Delivers messages from the outbox, one batch per call.</summary>
/// <remarks>
/// A background service calls it in a loop. Calling it directly is useful in tests and in
/// maintenance commands: when the task completes, the batch is done.
/// </remarks>
public interface IOutboxDispatcher
{
    /// <summary>
    /// Reads the messages that are due, invokes their subscribers and records every outcome.
    /// Returns at once with an empty result if another instance is already working.
    /// </summary>
    /// <param name="cancellationToken">Fires when the application stops.</param>
    /// <returns>What happened to the batch.</returns>
    Task<OutboxDispatchResult> DispatchBatchAsync(CancellationToken cancellationToken = default);
}

/// <summary>The outcome of one dispatcher pass.</summary>
/// <param name="Read">Messages read from the outbox.</param>
/// <param name="Delivered">Messages delivered, including those nobody subscribes to.</param>
/// <param name="Failed">Messages that failed and wait for the next attempt.</param>
/// <param name="Dead">Messages that were given up on.</param>
/// <param name="Unhandled">Delivered messages that had no subscribers.</param>
/// <param name="Removed">Old delivered messages deleted by the daily cleanup.</param>
public readonly record struct OutboxDispatchResult(
    int Read,
    int Delivered,
    int Failed,
    int Dead,
    int Unhandled,
    int Removed);
