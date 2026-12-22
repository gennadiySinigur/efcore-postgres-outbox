using Microsoft.EntityFrameworkCore;

namespace PostgresOutbox.Internal;

internal sealed class DeadLetters<TContext>(TContext context) : IDeadLetters
    where TContext : DbContext
{
    public async Task<IReadOnlyList<DeadLetter>> ReadAsync(
        Guid? after,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

        return await context.Set<OutboxMessage>()
            .Where(message => message.DeadAt != null)
            .Where(message => after == null || message.Id > after)
            .OrderBy(message => message.Id)
            .Take(take)
            .Select(message => new DeadLetter(
                message.Id,
                message.EventType,
                message.OccurredAt,
                message.DeadAt!.Value,
                message.Attempts,
                message.Error))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<bool> RequeueAsync(Guid messageId, CancellationToken cancellationToken)
    {
        // One statement with the condition inside: two people pressing the button at once is fine.
        var updated = await context.Set<OutboxMessage>()
            .Where(message => message.Id == messageId && message.DeadAt != null)
            .ExecuteUpdateAsync(
                row => row
                    .SetProperty(x => x.DeadAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.NextAttemptAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.Attempts, 0),
                cancellationToken)
            .ConfigureAwait(false);

        return updated == 1;
    }
}
