using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PostgresOutbox.Internal;

internal sealed class OutboxDispatcher<TContext>(
    IServiceScopeFactory scopes,
    IOptions<OutboxOptions> options,
    TimeProvider time,
    ILogger<OutboxDispatcher<TContext>> logger) : IOutboxDispatcher
    where TContext : DbContext
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromDays(1);

    private readonly OutboxOptions _options = options.Value;

    // In memory on purpose: an extra cleanup after a restart is harmless.
    private DateTimeOffset? _lastCleanupAt;

    public async Task<OutboxDispatchResult> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using var _ = scope.ConfigureAwait(false);
        var context = scope.ServiceProvider.GetRequiredService<TContext>();

        var advisoryLock = await AdvisoryLock
            .TryAcquireAsync(context, _options.AdvisoryLockKey, cancellationToken)
            .ConfigureAwait(false);

        if (advisoryLock is null)
        {
            logger.BatchSkipped();
            return default;
        }

        await using (advisoryLock.ConfigureAwait(false))
        {
            var result = await DispatchAsync(context, cancellationToken).ConfigureAwait(false);
            var removed = await CleanUpAsync(context, cancellationToken).ConfigureAwait(false);

            return result with { Removed = removed };
        }
    }

    private async Task<OutboxDispatchResult> DispatchAsync(
        TContext context,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var messages = await context.Set<OutboxMessage>()
            .AsNoTracking()
            .Where(message =>
                message.ProcessedAt == null
                && message.DeadAt == null
                && (message.NextAttemptAt == null || message.NextAttemptAt <= now))
            .OrderBy(message => message.OccurredAt)
            .ThenBy(message => message.Id)
            .Take(_options.BatchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = new OutboxDispatchResult { Read = messages.Count };

        foreach (var message in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            result = message.ResolveEventType() is { } eventType
                ? await DeliverAsync(context, message, eventType, result, cancellationToken).ConfigureAwait(false)
                : await BuryUnknownTypeAsync(context, message, result).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<OutboxDispatchResult> DeliverAsync(
        TContext context,
        OutboxMessage message,
        Type eventType,
        OutboxDispatchResult result,
        CancellationToken cancellationToken)
    {
        int handlers;

        try
        {
            // A scope per message: a subscriber must not see entities tracked by the previous one.
            var scope = scopes.CreateAsyncScope();
            await using var _ = scope.ConfigureAwait(false);

            handlers = await EventInvoker.For(eventType)
                .InvokeAsync(scope.ServiceProvider, message.Deserialize(eventType), cancellationToken)
                .ConfigureAwait(false);
        }
#pragma warning disable CA1031 // One failing subscriber must not hold up the rest of the outbox.
        // The filter looks at our own token and not at the exception type: an HttpClient timeout is
        // an OperationCanceledException too, and it is an ordinary failed attempt.
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return await RecordFailureAsync(context, message, exception, result).ConfigureAwait(false);
        }

        // No cancellation from here on: the subscribers have run, and losing the mark on shutdown
        // would only cause a duplicate.
        var now = time.GetUtcNow();
        await Row(context, message)
            .ExecuteUpdateAsync(
                row => row
                    .SetProperty(x => x.ProcessedAt, now)
                    .SetProperty(x => x.Error, (string?)null),
                CancellationToken.None)
            .ConfigureAwait(false);

        if (handlers == 0)
        {
            logger.DeliveredWithoutSubscribers(message.Id, message.EventType);
            result = result with { Unhandled = result.Unhandled + 1 };
        }

        return result with { Delivered = result.Delivered + 1 };
    }

    private async Task<OutboxDispatchResult> RecordFailureAsync(
        TContext context,
        OutboxMessage message,
        Exception exception,
        OutboxDispatchResult result)
    {
        var attempt = message.Attempts + 1;
        var error = ErrorText.From(exception);
        var now = time.GetUtcNow();
        logger.DeliveryFailed(exception, message.Id, message.EventType, attempt);

        if (attempt >= _options.MaxAttempts)
        {
            await Row(context, message)
                .ExecuteUpdateAsync(
                    row => row
                        .SetProperty(x => x.Attempts, attempt)
                        .SetProperty(x => x.Error, error)
                        .SetProperty(x => x.NextAttemptAt, (DateTimeOffset?)null)
                        .SetProperty(x => x.DeadAt, now),
                    CancellationToken.None)
                .ConfigureAwait(false);
            logger.MessageDead(message.Id, message.EventType, attempt);

            return result with { Dead = result.Dead + 1 };
        }

        var nextAttemptAt = now + RetryDelay.After(attempt, _options.MaxRetryDelay);
        await Row(context, message)
            .ExecuteUpdateAsync(
                row => row
                    .SetProperty(x => x.Attempts, attempt)
                    .SetProperty(x => x.Error, error)
                    .SetProperty(x => x.NextAttemptAt, nextAttemptAt),
                CancellationToken.None)
            .ConfigureAwait(false);

        return result with { Failed = result.Failed + 1 };
    }

    /// <summary>The class is gone, and retrying would find exactly the same thing.</summary>
    private async Task<OutboxDispatchResult> BuryUnknownTypeAsync(
        TContext context,
        OutboxMessage message,
        OutboxDispatchResult result)
    {
        var now = time.GetUtcNow();
        var error = $"Event type '{message.EventType}' was not found or is not an integration event.";
        await Row(context, message)
            .ExecuteUpdateAsync(
                row => row
                    .SetProperty(x => x.Error, error)
                    .SetProperty(x => x.DeadAt, now),
                CancellationToken.None)
            .ConfigureAwait(false);
        logger.UnknownEventType(message.Id, message.EventType);

        return result with { Dead = result.Dead + 1 };
    }

    /// <summary>Once a day, deletes old delivered messages in batches. Dead ones are never touched.</summary>
    private async Task<int> CleanUpAsync(TContext context, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        if (_options.Retention == TimeSpan.Zero || now - _lastCleanupAt < CleanupInterval)
        {
            return 0;
        }

        var threshold = now - _options.Retention;
        var removed = 0;
        int batch;

        do
        {
            var expired = context.Set<OutboxMessage>()
                .Where(message => message.ProcessedAt < threshold)
                .OrderBy(message => message.ProcessedAt)
                .Select(message => message.Id)
                .Take(_options.BatchSize);

            batch = await context.Set<OutboxMessage>()
                .Where(message => expired.Contains(message.Id))
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            removed += batch;
        }
        while (batch == _options.BatchSize);

        _lastCleanupAt = now;

        if (removed > 0)
        {
            logger.CleanedUp(removed);
        }

        return removed;
    }

    private static IQueryable<OutboxMessage> Row(TContext context, OutboxMessage message) =>
        context.Set<OutboxMessage>().Where(row => row.Id == message.Id);
}
