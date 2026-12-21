using Medix.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

internal sealed class SyncWorker(
    IServiceScopeFactory scopeFactory,
    SyncTrigger trigger,
    IOptions<MedixOptions> medixOptions,
    IOptions<SyncOptions> syncOptions,
    ILogger<SyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (medixOptions.Value.Mode != AppMode.Edge || !syncOptions.Value.WorkerEnabled)
        {
            return;
        }

        // Small startup delay so DB initialization finishes first.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(5, syncOptions.Value.WorkerIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
                await coordinator.RunSyncCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Unhandled exception in Edge SyncWorker");
            }

            try
            {
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var waitTrigger = trigger.Reader.WaitToReadAsync(delayCts.Token).AsTask();
                var waitTimer = Task.Delay(interval, delayCts.Token);
                var finished = await Task.WhenAny(waitTrigger, waitTimer);
                delayCts.Cancel();

                if (finished == waitTrigger && !stoppingToken.IsCancellationRequested)
                {
                    while (trigger.Reader.TryRead(out _)) { }
                    // Debounce briefly so multi-DbContext posts batch into one push.
                    await Task.Delay(TimeSpan.FromMilliseconds(250), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
