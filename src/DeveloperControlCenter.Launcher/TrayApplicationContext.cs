namespace DeveloperControlCenter.Launcher;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer? _autoExitTimer;

    public TrayApplicationContext(Func<string?> readLanguage, TimeSpan? autoExitAfter = null)
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem();
        open.Click += (_, _) => LauncherRuntime.OpenBrowser();
        var exit = new ToolStripMenuItem();
        exit.Click += (_, _) => ExitThread();
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);
        void ApplyLanguage()
        {
            var language = readLanguage() ?? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            (open.Text, exit.Text) = LabelsFor(language);
        }
        ApplyLanguage();
        menu.Opening += (_, _) => ApplyLanguage();

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Developer Control Center",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => LauncherRuntime.OpenBrowser();

        if (autoExitAfter is { } duration)
        {
            _autoExitTimer = new System.Windows.Forms.Timer { Interval = Math.Max(1, (int)duration.TotalMilliseconds) };
            _autoExitTimer.Tick += (_, _) => ExitThread();
            _autoExitTimer.Start();
        }
    }

    internal static (string Open, string Exit) LabelsFor(string language) => language == "es"
        ? ("Abrir Developer Control Center", "Salir")
        : ("Open Developer Control Center", "Exit");

    protected override void ExitThreadCore()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _autoExitTimer?.Stop();
        _autoExitTimer?.Dispose();
        base.ExitThreadCore();
    }
}
