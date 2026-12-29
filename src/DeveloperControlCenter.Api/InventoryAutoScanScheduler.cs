using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Infrastructure.Inventory;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Api;

public sealed class InventoryAutoScanScheduler(
    IServiceScopeFactory scopeFactory,
    IDbContextFactory<ControlCenterDbContext> databases,
    RepositoryScanCoordinator scanCoordinator,
    TimeProvider timeProvider,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<InventoryAutoScanScheduler> logger,
    HostReadiness readiness) : BackgroundService
{
    public const int DefaultIntervalMinutes = 15;
    public const int DefaultInitialDelaySeconds = 45;

    public static bool ShouldRun(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue("Automation:EnableLocalAutoScan", true))
            return false;
        if (environment.IsEnvironment("Testing") && !configuration.GetValue("Automation:EnableInTesting", false))
            return false;
        return true;
    }

    public static TimeSpan ResolveInterval(IConfiguration configuration) =>
        TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Automation:LocalScanIntervalMinutes", DefaultIntervalMinutes), 1, 1440));

    public static TimeSpan ResolveInitialDelay(IConfiguration configuration) =>
        TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Automation:InitialScanDelaySeconds", DefaultInitialDelaySeconds), 0, 3600));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!ShouldRun(configuration, environment)) return;
        if (!await readiness.WaitUntilReadyAsync(stoppingToken)) return;

        var initialDelay = ResolveInitialDelay(configuration);
        if (initialDelay > TimeSpan.Zero)
        {
            try { await Task.Delay(initialDelay, timeProvider, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }

        await RunCycleAsync(stoppingToken);

        using var timer = new PeriodicTimer(ResolveInterval(configuration), timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunCycleAsync(stoppingToken);
        }
    }

    public async Task<int> RunCycleAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> rootIds;
        try
        {
            await using var database = await databases.CreateDbContextAsync(cancellationToken);
            var roots = await database.ScanRoots.AsNoTracking()
                .Select(root => new { root.Id, root.LastScannedAtUtc })
                .ToListAsync(cancellationToken);
            rootIds = roots
                .OrderBy(root => root.LastScannedAtUtc ?? DateTimeOffset.MinValue)
                .Select(root => root.Id)
                .ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Automatic local inventory scan could not load scan roots ({ErrorType}).", ex.GetType().Name);
            return 0;
        }

        var scanned = 0;
        foreach (var rootId in rootIds)
        {
            if (cancellationToken.IsCancellationRequested) break;
            if (scanCoordinator.IsActiveForRoot(rootId)) continue;

            try
            {
                var result = await scanCoordinator.ScanRootAsync(rootId, cancellationToken);
                if (result.Status is "completed" or "partial")
                {
                    scanned++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Automatic local scan failed for root {RootId} ({ErrorType}).", rootId, ex.GetType().Name);
            }
        }

        if (scanned > 0 && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var alerts = scope.ServiceProvider.GetRequiredService<IAlertApplicationService>();
                await alerts.EvaluateAsync(fullReconciliation: false, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                logger.LogWarning("Post-scan alert evaluation failed ({ErrorType}).", ex.GetType().Name);
            }
        }

        return scanned;
    }
}
