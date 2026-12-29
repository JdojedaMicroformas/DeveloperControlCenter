using System.Net.Sockets;

namespace DeveloperControlCenter.Launcher;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (!OperatingSystem.IsWindows()) return 2;

        (string MutexName, string PipeName) names;
        try { names = LauncherIdentity.CreateNames(); }
        catch
        {
            ShowError("Developer Control Center could not identify the current Windows user.");
            return 2;
        }

        var launcherPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(launcherPath))
        {
            ShowError("Developer Control Center could not determine its application location.");
            return 2;
        }

        if (!InstanceMutexLease.TryAcquire(names.MutexName, out var lease))
        {
            var result = ExistingInstanceClient.TryOpenAsync(names.PipeName, launcherPath).GetAwaiter().GetResult();
            if (result == ExistingInstanceResult.VerifiedAndOpened) return 0;
            ShowError("Another application may be using the local DCC port, or the existing instance could not be verified. No second host was started.");
            return 3;
        }

        var runtime = new LauncherRuntime();
        string? startupError = null;
        var smokeMode = string.Equals(Environment.GetEnvironmentVariable("DCC_LAUNCHER_SMOKE_TEST"), "1", StringComparison.Ordinal);
        var startInTray = args.Any(arg => string.Equals(arg, WindowsStartupRegistration.TrayArgument, StringComparison.OrdinalIgnoreCase));
        StartupDiagnosticLog.Record("start-requested", runtime.StartupStage, GetComponent(runtime.StartupStage), runtime);
        try
        {
            runtime.StartAsync(names.PipeName, CancellationToken.None).GetAwaiter().GetResult();
            if (smokeMode)
            {
                StartupDiagnosticLog.Record("smoke-host-ready", runtime.StartupStage, GetComponent(runtime.StartupStage), runtime);
            }
            else if (!startInTray)
            {
                runtime.SetStartupStage("open-browser");
                LauncherRuntime.OpenBrowser();
            }

            runtime.SetStartupStage(smokeMode ? "smoke-tray-ui" : "tray-ui");
            System.Windows.Forms.Application.Run(new TrayApplicationContext(
                () => runtime.UiLanguage,
                smokeMode ? TimeSpan.FromSeconds(30) : null,
                launcherPath,
                smokeMode ? null : runtime.GetTrayHealthSnapshotAsync));
            if (smokeMode)
            {
                runtime.SetStartupStage("smoke-complete");
                StartupDiagnosticLog.Record("smoke-complete", runtime.StartupStage, GetComponent(runtime.StartupStage), runtime);
            }
        }
        catch (Exception exception)
        {
            startupError = GetSafeStartupMessage(exception, runtime.StartupStage);
            StartupDiagnosticLog.Record("startup-failed", runtime.StartupStage, GetComponent(runtime.StartupStage, exception), runtime, exception);
        }
        finally
        {
            try { runtime.StopAsync().GetAwaiter().GetResult(); }
            catch (Exception exception)
            {
                StartupDiagnosticLog.Record("shutdown-failed", runtime.StartupStage, GetComponent(runtime.StartupStage), runtime, exception);
                startupError ??= "Developer Control Center closed with a local shutdown error. Restart the application before retrying.";
            }
            lease?.Dispose();
            StartupDiagnosticLog.Record("shutdown-complete", runtime.StartupStage, GetComponent(runtime.StartupStage), runtime);
        }

        if (startupError is not null && !smokeMode) ShowError(startupError);
        return startupError is null ? 0 : 1;
    }

    private static string GetSafeStartupMessage(Exception exception, string startupStage)
    {
        if (ContainsAddressInUse(exception))
            return "Port 5191 is already in use by another process. Developer Control Center did not start or migrate its database.";

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("stage Lock", StringComparison.OrdinalIgnoreCase))
                return "The DCC database is already in use by another instance. No second host was started.";
            if (current.Message.Contains("stage Directory", StringComparison.OrdinalIgnoreCase))
                return "The DCC data directory is unavailable or cannot be written.";
            if (current.Message.Contains("stage Integrity", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("stage Schema", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("stage Backup", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("stage Migration", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("stage Promotion", StringComparison.OrdinalIgnoreCase))
                return "DCC database startup did not complete. Existing data and backups were left for manual review.";
        }
        if (startupStage == "tray-ui")
            return "The local host started, but the Windows tray interface could not initialize. The host was stopped and its database lock released.";
        if (startupStage == "open-browser")
            return "The local host started, but launcher startup did not complete. The host was stopped and its database lock released.";
        return startupStage switch
        {
            "host-readiness" => $"DCC startup failed while validating host readiness ({exception.GetType().Name}, 0x{exception.HResult:X8}). See the local startup diagnostic log.",
            "instance-pipe" => $"DCC startup failed while preparing single-instance coordination ({exception.GetType().Name}, 0x{exception.HResult:X8}). See the local startup diagnostic log.",
            "host-composition" => $"DCC startup failed while composing the host ({exception.GetType().Name}, 0x{exception.HResult:X8}). See the local startup diagnostic log.",
            _ => $"DCC startup failed during {startupStage} ({exception.GetType().Name}, 0x{exception.HResult:X8}). See the local startup diagnostic log."
        };
    }

    private static string GetComponent(string stage, Exception? exception = null)
    {
        if (stage == "host-start")
        {
            for (var current = exception; current is not null; current = current.InnerException)
            {
                if (current.Message.Contains("stage Directory", StringComparison.OrdinalIgnoreCase)) return "SQLite data directory";
                if (current.Message.Contains("stage Lock", StringComparison.OrdinalIgnoreCase)) return "SQLite exclusive lock";
                if (current.Message.Contains("stage Backup", StringComparison.OrdinalIgnoreCase)) return "SQLite online backup";
                if (current.Message.Contains("stage Migration", StringComparison.OrdinalIgnoreCase)) return "SQLite migration staging";
                if (current.Message.Contains("stage Integrity", StringComparison.OrdinalIgnoreCase)) return "SQLite integrity verification";
                if (current.Message.Contains("stage Schema", StringComparison.OrdinalIgnoreCase)) return "SQLite schema compatibility";
                if (current.Message.Contains("stage Promotion", StringComparison.OrdinalIgnoreCase)) return "SQLite migration promotion";
                if (current is System.Net.Sockets.SocketException socket && socket.SocketErrorCode == System.Net.Sockets.SocketError.AddressAlreadyInUse)
                    return "Kestrel loopback listener";
            }
        }

        return stage switch
        {
            "host-composition" => "ASP.NET Core composition",
            "host-start" => "Kestrel and SQLite startup",
            "host-readiness" => "ASP.NET Core readiness and loopback binding",
            "instance-pipe" => "Named pipe coordination",
            "smoke-tray-ui" => "Windows Forms tray initialization",
            "open-browser" => "Default browser",
            "tray-ui" => "Windows Forms tray",
            "stop-instance-pipe" => "Named pipe shutdown",
            "stop-host" => "ASP.NET Core shutdown",
            _ => "Launcher"
        };
    }

    private static bool ContainsAddressInUse(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
            if (current is SocketException socket && socket.SocketErrorCode == SocketError.AddressAlreadyInUse)
                return true;
        return false;
    }

    private static void ShowError(string message) =>
        MessageBox.Show(message, "Developer Control Center", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
