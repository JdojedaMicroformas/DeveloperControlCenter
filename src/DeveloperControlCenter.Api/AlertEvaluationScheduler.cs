using DeveloperControlCenter.Application.Alerts;

namespace DeveloperControlCenter.Api;

public sealed class AlertEvaluationScheduler(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<AlertEvaluationScheduler> logger, HostReadiness readiness) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FullReconciliationInterval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await readiness.WaitUntilReadyAsync(stoppingToken)) return;
        var lastFullReconciliation = timeProvider.GetUtcNow();
        await RunAsync(false, stoppingToken);
        using var timer = new PeriodicTimer(Interval, timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var full = timeProvider.GetUtcNow() - lastFullReconciliation >= FullReconciliationInterval;
            await RunAsync(full, stoppingToken);
            if (full) lastFullReconciliation = timeProvider.GetUtcNow();
        }
    }

    private async Task RunAsync(bool full, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IAlertApplicationService>();
            await service.EvaluateAsync(full, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogWarning("Local alert evaluation failed ({ErrorType}); details are omitted from logs.", ex.GetType().Name);
        }
    }
}
