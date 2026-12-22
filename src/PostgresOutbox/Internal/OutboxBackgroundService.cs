using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PostgresOutbox.Internal;

/// <summary>Only the loop; everything worth testing is in <see cref="IOutboxDispatcher"/>.</summary>
internal sealed class OutboxBackgroundService(
    IOutboxDispatcher dispatcher,
    IOptions<OutboxOptions> options,
    ILogger<OutboxBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.RunDispatcher)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.PollInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await DrainAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is stopping.
        }
    }

    /// <summary>Works without pauses while full batches keep coming.</summary>
    private async Task DrainAsync(CancellationToken stoppingToken)
    {
        try
        {
            OutboxDispatchResult result;

            do
            {
                result = await dispatcher.DispatchBatchAsync(stoppingToken).ConfigureAwait(false);
            }
            while (result.Read == options.Value.BatchSize);
        }
#pragma warning disable CA1031 // A database outage must not end the loop until the next deployment.
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.PassFailed(exception);
        }
    }
}
