using Microsoft.EntityFrameworkCore;

namespace PostgresOutbox.Internal;

/// <summary>
/// Keeps two application instances from delivering the same batch: a session-level Postgres
/// advisory lock on the very connection that reads the batch and records the outcomes.
/// </summary>
/// <remarks>
/// If the process dies, Postgres closes the session and releases the lock, so there is no lease
/// to expire. Row locks (<c>FOR UPDATE SKIP LOCKED</c>) would require one transaction held open
/// for as long as the subscribers run.
/// </remarks>
internal sealed class AdvisoryLock : IAsyncDisposable
{
    private readonly DbContext _context;
    private readonly long _key;

    private AdvisoryLock(DbContext context, long key)
    {
        _context = context;
        _key = key;
    }

    public static async Task<AdvisoryLock?> TryAcquireAsync(
        DbContext context,
        long key,
        CancellationToken cancellationToken)
    {
        // An explicitly opened connection stays open until it is closed, and the lock lives with it.
        await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var acquired = await context.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_lock({key}) AS \"Value\"")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        // When another instance holds the lock, disposing the context's scope returns the connection.
        return acquired ? new AdvisoryLock(context, key) : null;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _context.Database
                .ExecuteSqlAsync($"SELECT pg_advisory_unlock({_key})", CancellationToken.None)
                .ConfigureAwait(false);
        }
        finally
        {
            await _context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }
}
