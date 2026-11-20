using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Api;

public sealed class JiraSyncScheduler(IServiceScopeFactory scopes, IDbContextFactory<ControlCenterDbContext> databases, TimeProvider clock, ILogger<JiraSyncScheduler> logger, HostReadiness readiness) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await readiness.WaitUntilReadyAsync(stoppingToken)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var database = await databases.CreateDbContextAsync(stoppingToken);
                var connections = await database.JiraInstances.AsNoTracking()
                    .Where(x => x.State == JiraConnectionState.Connected || x.State == JiraConnectionState.Offline || x.State == JiraConnectionState.RateLimited || x.State == JiraConnectionState.Error)
                    .ToListAsync(stoppingToken);
                var now = clock.GetUtcNow();
                foreach (var connection in connections.Where(x => x.NextSyncAtUtc is null || x.NextSyncAtUtc <= now))
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        var service = scope.ServiceProvider.GetRequiredService<IJiraApplicationService>();
                        var full = connection.LastFullSyncAtUtc is null || connection.LastFullSyncAtUtc < now.AddDays(-7);
                        await service.SynchronizeAsync(connection.Id, full, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                    catch { logger.LogWarning("Scheduled Jira read sync failed for connection {ConnectionId}; details are omitted to avoid logging remote payloads.", connection.Id); }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch { logger.LogWarning("Jira sync scheduler encountered a local error; details are omitted to avoid logging remote payloads."); }
        }
    }
}
