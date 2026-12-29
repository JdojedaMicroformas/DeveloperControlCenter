namespace DeveloperControlCenter.Launcher;

internal sealed record TrayHealthSnapshot(
    int ActiveAlerts,
    int CriticalAlerts,
    int DirtyRepositories,
    IReadOnlyCollection<Guid> CriticalAlertIds,
    string? LatestCriticalTitle = null);

internal sealed class TrayNotificationTracker
{
    private readonly HashSet<Guid> _seenCriticalIds = [];

    public IReadOnlyList<Guid> Observe(IReadOnlyCollection<Guid> activeCriticalIds)
    {
        var activeSet = activeCriticalIds.ToHashSet();
        _seenCriticalIds.RemoveWhere(id => !activeSet.Contains(id));
        return activeSet.Where(id => _seenCriticalIds.Add(id)).ToArray();
    }
}

internal sealed class TrayApplicationContext : ApplicationContext
{
    private const int MaxTooltipLength = 63;
    private static readonly TimeSpan InitialPollDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HealthPollInterval = TimeSpan.FromSeconds(60);

    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer? _autoExitTimer;
    private readonly System.Windows.Forms.Timer? _healthTimer;
    private readonly Func<string?> _readLanguage;
    private readonly Func<CancellationToken, Task<TrayHealthSnapshot?>>? _readHealthSnapshot;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TrayNotificationTracker _notificationTracker = new();
    private TrayHealthSnapshot? _latestSnapshot;
    private bool _pollInFlight;

    public TrayApplicationContext(
        Func<string?> readLanguage,
        TimeSpan? autoExitAfter = null,
        string? executablePath = null,
        Func<CancellationToken, Task<TrayHealthSnapshot?>>? readHealthSnapshot = null)
    {
        _readLanguage = readLanguage;
        _readHealthSnapshot = readHealthSnapshot;

        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem();
        open.Click += (_, _) => LauncherRuntime.OpenBrowser();

        var alerts = new ToolStripMenuItem();
        alerts.Click += (_, _) => LauncherRuntime.OpenBrowser("alerts");

        ToolStripMenuItem? startWithWindows = null;
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            startWithWindows = new ToolStripMenuItem
            {
                CheckOnClick = false,
                Checked = WindowsStartupRegistration.IsEnabled(executablePath)
            };
            startWithWindows.Click += (_, _) =>
            {
                var nextState = !startWithWindows.Checked;
                if (WindowsStartupRegistration.TrySetEnabled(executablePath, nextState))
                {
                    startWithWindows.Checked = WindowsStartupRegistration.IsEnabled(executablePath);
                }
            };
        }

        var exit = new ToolStripMenuItem();
        exit.Click += (_, _) => ExitThread();

        menu.Items.Add(open);
        menu.Items.Add(alerts);
        menu.Items.Add(new ToolStripSeparator());
        if (startWithWindows is not null)
        {
            menu.Items.Add(startWithWindows);
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(exit);

        void ApplyLanguage()
        {
            var language = CurrentLanguage();
            (open.Text, exit.Text) = LabelsFor(language);
            var (alertsLabel, startupLabel) = ExtraLabelsFor(language);
            alerts.Text = alertsLabel;
            if (startWithWindows is not null)
            {
                startWithWindows.Text = startupLabel;
                startWithWindows.Checked = WindowsStartupRegistration.IsEnabled(executablePath!);
            }
            if (_trayIcon is not null && _latestSnapshot is not null)
            {
                _trayIcon.Text = TooltipFor(language, _latestSnapshot);
            }
        }

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Developer Control Center",
            ContextMenuStrip = menu,
            Visible = true
        };
        ApplyLanguage();
        menu.Opening += (_, _) => ApplyLanguage();
        _trayIcon.DoubleClick += (_, _) => LauncherRuntime.OpenBrowser();
        _trayIcon.BalloonTipClicked += (_, _) => LauncherRuntime.OpenBrowser("alerts");

        if (_readHealthSnapshot is not null && autoExitAfter is null)
        {
            _healthTimer = new System.Windows.Forms.Timer { Interval = (int)InitialPollDelay.TotalMilliseconds };
            _healthTimer.Tick += async (_, _) =>
            {
                if (_healthTimer is not null && _healthTimer.Interval != (int)HealthPollInterval.TotalMilliseconds)
                {
                    _healthTimer.Interval = (int)HealthPollInterval.TotalMilliseconds;
                }
                await RefreshHealthAsync();
            };
            _healthTimer.Start();
        }

        if (autoExitAfter is { } duration)
        {
            _autoExitTimer = new System.Windows.Forms.Timer { Interval = Math.Max(1, (int)duration.TotalMilliseconds) };
            _autoExitTimer.Tick += (_, _) => ExitThread();
            _autoExitTimer.Start();
        }
    }

    private string CurrentLanguage() =>
        _readLanguage() ?? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    private async Task RefreshHealthAsync()
    {
        if (_pollInFlight || _readHealthSnapshot is null || _shutdown.IsCancellationRequested)
            return;

        _pollInFlight = true;
        try
        {
            var snapshot = await _readHealthSnapshot(_shutdown.Token);
            if (snapshot is null || _shutdown.IsCancellationRequested)
                return;

            _latestSnapshot = snapshot;
            var language = CurrentLanguage();
            _trayIcon.Text = TooltipFor(language, snapshot);

            var newlyDetected = _notificationTracker.Observe(snapshot.CriticalAlertIds);
            if (newlyDetected.Count > 0)
            {
                var (title, body) = CriticalNotificationFor(language, newlyDetected.Count, snapshot.LatestCriticalTitle);
                _trayIcon.ShowBalloonTip(5000, title, body, ToolTipIcon.Warning);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch
        {
            // Keep tray icon responsive even if a local poll fails temporarily.
        }
        finally
        {
            _pollInFlight = false;
        }
    }

    internal static (string Open, string Exit) LabelsFor(string language) => language == "es"
        ? ("Abrir Developer Control Center", "Salir")
        : ("Open Developer Control Center", "Exit");

    internal static (string Alerts, string StartWithWindows) ExtraLabelsFor(string language) => language == "es"
        ? ("Ver alertas", "Iniciar con Windows")
        : ("View alerts", "Start with Windows");

    internal static string TooltipFor(string language, TrayHealthSnapshot snapshot)
    {
        var isSpanish = language == "es";
        string text;
        if (snapshot.CriticalAlerts > 0)
        {
            text = isSpanish
                ? $"DCC · {snapshot.CriticalAlerts} {(snapshot.CriticalAlerts == 1 ? "crítica" : "críticas")} · {snapshot.ActiveAlerts} {(snapshot.ActiveAlerts == 1 ? "alerta" : "alertas")}"
                : $"DCC · {snapshot.CriticalAlerts} critical · {snapshot.ActiveAlerts} {(snapshot.ActiveAlerts == 1 ? "alert" : "alerts")}";
        }
        else if (snapshot.ActiveAlerts > 0 && snapshot.DirtyRepositories > 0)
        {
            text = isSpanish
                ? $"DCC · {snapshot.ActiveAlerts} {(snapshot.ActiveAlerts == 1 ? "alerta" : "alertas")} · {snapshot.DirtyRepositories} {(snapshot.DirtyRepositories == 1 ? "repo sucio" : "repos sucios")}"
                : $"DCC · {snapshot.ActiveAlerts} {(snapshot.ActiveAlerts == 1 ? "alert" : "alerts")} · {snapshot.DirtyRepositories} dirty {(snapshot.DirtyRepositories == 1 ? "repo" : "repos")}";
        }
        else if (snapshot.ActiveAlerts > 0)
        {
            text = isSpanish
                ? $"DCC · {snapshot.ActiveAlerts} {(snapshot.ActiveAlerts == 1 ? "alerta activa" : "alertas activas")}"
                : $"DCC · {snapshot.ActiveAlerts} active {(snapshot.ActiveAlerts == 1 ? "alert" : "alerts")}";
        }
        else if (snapshot.DirtyRepositories > 0)
        {
            text = isSpanish
                ? $"DCC · {snapshot.DirtyRepositories} {(snapshot.DirtyRepositories == 1 ? "repo con cambios" : "repos con cambios")}"
                : $"DCC · {snapshot.DirtyRepositories} dirty {(snapshot.DirtyRepositories == 1 ? "repo" : "repos")}";
        }
        else
        {
            text = isSpanish ? "DCC · Todo al día" : "DCC · All clear";
        }

        return ClampTooltip(text);
    }

    internal static (string Title, string Body) CriticalNotificationFor(string language, int newCriticalCount, string? latestTitle)
    {
        var isSpanish = language == "es";
        var title = isSpanish
            ? (newCriticalCount == 1 ? "Alerta crítica en DCC" : $"{newCriticalCount} alertas críticas en DCC")
            : (newCriticalCount == 1 ? "Critical alert in DCC" : $"{newCriticalCount} critical alerts in DCC");

        if (!string.IsNullOrWhiteSpace(latestTitle))
        {
            var body = isSpanish
                ? $"{latestTitle.Trim()} — Haz clic para abrir Alertas."
                : $"{latestTitle.Trim()} — Click to open Alerts.";
            return (title, body);
        }

        var fallback = isSpanish
            ? "Hay alertas críticas activas que requieren atención. Haz clic para revisarlas."
            : "Critical alerts require your attention. Click to review.";
        return (title, fallback);
    }

    internal static string ClampTooltip(string value) =>
        value.Length <= MaxTooltipLength ? value : string.Concat(value.AsSpan(0, MaxTooltipLength - 1), "…");

    protected override void ExitThreadCore()
    {
        _shutdown.Cancel();
        _healthTimer?.Stop();
        _healthTimer?.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _autoExitTimer?.Stop();
        _autoExitTimer?.Dispose();
        _shutdown.Dispose();
        base.ExitThreadCore();
    }
}
