using System.Diagnostics;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DeveloperControlCenter.Launcher;

internal sealed class LauncherRuntime
{
    private readonly ApiHostOptions _runtimeOptions;
    private readonly bool _startInstancePipe;
    private WebApplication? _host;
    private InstancePipeServer? _pipeServer;

    public LauncherRuntime(ApiHostOptions? runtimeOptions = null, bool startInstancePipe = true)
    {
        _runtimeOptions = runtimeOptions ?? new ApiHostOptions(LauncherMode: true, LoopbackPort: LauncherIdentity.Port,
            ContentRootPath: AppContext.BaseDirectory, EnvironmentName: Environments.Production);
        _startInstancePipe = startInstancePipe;
    }

    public string StartupStage { get; private set; } = "host-composition";
    public bool HostStarted { get; private set; }
    public bool HostReady => _host?.Services.GetService<HostReadiness>()?.IsReady ?? false;
    public bool DatabaseLockHeld => _host?.Services.GetService<HostReadiness>()?.DatabaseLockHeld ?? false;
    internal IServiceProvider? Services => _host?.Services;
    internal string? UiLanguage => Services?.GetRequiredService<UiLanguagePreference>().Language;
    public IReadOnlyCollection<string> ListenerAddresses =>
        _host?.Services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses.ToArray() ?? [];

    public void SetStartupStage(string stage) => StartupStage = stage;

    public async Task StartAsync(string pipeName, CancellationToken cancellationToken)
    {
        StartupStage = "host-composition";
        _host = ApiHost.Build([], _runtimeOptions);

        StartupStage = "host-start";
        await _host.StartAsync(cancellationToken);

        HostStarted = true;
        StartupStage = "host-readiness";
        if (!HostReady)
            throw new InvalidOperationException("The ASP.NET Core host did not report completed local database initialization.");
        if (!HasExpectedLoopbackListener())
            throw new InvalidOperationException("The ASP.NET Core host did not bind the configured loopback listener.");
        if (_startInstancePipe)
        {
            StartupStage = "instance-pipe";
            _pipeServer = new InstancePipeServer(pipeName, OpenBrowser);
            _pipeServer.Start();
        }
        StartupStage = "ready";
        StartupDiagnosticLog.Record("ready", StartupStage, "launcher-runtime", this);
    }

    private bool HasExpectedLoopbackListener()
    {
        if (_runtimeOptions.LoopbackPort > 0)
            return ListenerAddresses.Contains($"http://127.0.0.1:{_runtimeOptions.LoopbackPort}", StringComparer.OrdinalIgnoreCase);
        return ListenerAddresses.Any(address => Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
            uri.Host == "127.0.0.1" && uri.Port > 0);
    }

    public async Task StopAsync()
    {
        Exception? shutdownFailure = null;
        StartupStage = "stop-instance-pipe";
        if (_pipeServer is not null)
        {
            try { await _pipeServer.StopAsync(); }
            catch (Exception exception) { shutdownFailure = exception; }
            finally { _pipeServer = null; }
        }

        if (_host is not null)
        {
            StartupStage = "stop-host";
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await _host.StopAsync(timeout.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception exception) { shutdownFailure ??= exception; }
            finally
            {
                try { await _host.DisposeAsync(); }
                catch (Exception exception) { shutdownFailure ??= exception; }
                finally
                {
                    _host = null;
                    HostStarted = false;
                }
            }
        }
        StartupStage = "stopped";
        if (shutdownFailure is not null) throw new InvalidOperationException("A local runtime component failed to stop cleanly.", shutdownFailure);
    }

    public async Task<TrayHealthSnapshot?> GetTrayHealthSnapshotAsync(CancellationToken cancellationToken)
    {
        if (_host is null || !HostReady) return null;

        try
        {
            var alerts = _host.Services.GetRequiredService<IAlertApplicationService>();
            var activePage = await alerts.GetAlertsAsync(
                new AlertFilter(null, AlertState.Active, null, null, null, null, null, 1, 100),
                cancellationToken);
            var unsuppressed = activePage.Items.Where(item => !item.IsSuppressed).ToArray();
            var critical = unsuppressed.Where(item => item.Severity == AlertSeverity.Critical).ToArray();

            var dbFactory = _host.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>();
            await using var database = await dbFactory.CreateDbContextAsync(cancellationToken);
            var dirtyRepositories = await database.Repositories.AsNoTracking()
                .CountAsync(repo => repo.IsAccessible && repo.Status == RepositoryStatus.Dirty, cancellationToken);

            var activeCount = Math.Max(unsuppressed.Length, activePage.TotalCount - (activePage.Items.Count - unsuppressed.Length));
            return new TrayHealthSnapshot(
                ActiveAlerts: Math.Max(0, activeCount),
                CriticalAlerts: critical.Length,
                DirtyRepositories: dirtyRepositories,
                CriticalAlertIds: critical.Select(item => item.Id).ToArray(),
                LatestCriticalTitle: critical.OrderByDescending(item => item.LastDetectedAtUtc).FirstOrDefault()?.Title);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    public static void OpenBrowser() => OpenBrowser(null);

    public static void OpenBrowser(string? hashFragment)
    {
        try
        {
            var url = string.IsNullOrWhiteSpace(hashFragment)
                ? LauncherIdentity.LocalUrl
                : $"{LauncherIdentity.LocalUrl}#{hashFragment.TrimStart('#')}";
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            MessageBox.Show("Developer Control Center is running locally, but Windows could not open the browser.",
                "Developer Control Center", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
