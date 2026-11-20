using System.Net.Sockets;

namespace DeveloperControlCenter.Launcher;

internal static class Program
{
    [STAThread]
    private static int Main()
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
        try
        {
            runtime.StartAsync(names.PipeName, CancellationToken.None).GetAwaiter().GetResult();
            LauncherRuntime.OpenBrowser();
            System.Windows.Forms.Application.Run(new TrayApplicationContext());
        }
        catch (Exception exception)
        {
            startupError = GetSafeStartupMessage(exception);
        }
        finally
        {
            try { runtime.StopAsync().GetAwaiter().GetResult(); }
            catch { startupError ??= "Developer Control Center closed with a local shutdown error. Restart the application before retrying."; }
            lease?.Dispose();
        }

        if (startupError is not null) ShowError(startupError);
        return startupError is null ? 0 : 1;
    }

    private static string GetSafeStartupMessage(Exception exception)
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
        return "Developer Control Center could not start. No credentials or internal error details are shown.";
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
