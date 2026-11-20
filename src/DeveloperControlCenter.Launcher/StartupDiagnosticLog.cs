using System.Text.Json;
using System.Net.Sockets;

namespace DeveloperControlCenter.Launcher;

/// <summary>Writes startup facts only; exception messages, paths, request bodies, and configuration are intentionally excluded.</summary>
internal static class StartupDiagnosticLog
{
    private const long MaximumLogBytes = 524_288;

    public static void Record(string eventName, string stage, string component, LauncherRuntime? runtime, Exception? exception = null)
    {
        try
        {
            var path = ResolvePath();
            var directory = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(directory)) return;
            Directory.CreateDirectory(directory);
            if (File.Exists(path) && new FileInfo(path).Length >= MaximumLogBytes) return;

            var record = new
            {
                timestampUtc = DateTimeOffset.UtcNow,
                eventName,
                stage,
                component,
                exceptionType = GetRootException(exception)?.GetType().FullName,
                exceptionHResult = GetRootException(exception)?.HResult,
                socketErrorCode = GetSocketErrorCode(exception),
                socketError = GetSocketError(exception),
                hostStarted = runtime?.HostStarted ?? false,
                hostReady = runtime?.HostReady ?? false,
                listenerAddresses = runtime?.ListenerAddresses ?? [],
                sqliteLockHeld = runtime?.DatabaseLockHeld ?? false
            };
            File.AppendAllText(path, JsonSerializer.Serialize(record) + Environment.NewLine);
        }
        catch
        {
            // Diagnostics must never prevent startup or shutdown.
        }
    }

    private static Exception? GetRootException(Exception? exception)
    {
        while (exception?.InnerException is not null) exception = exception.InnerException;
        return exception;
    }

    private static int? GetSocketErrorCode(Exception? exception) => GetRootException(exception) is SocketException socket
        ? (int)socket.SocketErrorCode
        : null;

    private static string? GetSocketError(Exception? exception) => GetRootException(exception) is SocketException socket
        ? socket.SocketErrorCode.ToString()
        : null;

    private static string ResolvePath()
    {
        var configuredPath = Environment.GetEnvironmentVariable("DCC_LAUNCHER_DIAGNOSTICS_PATH");
        if (!string.IsNullOrWhiteSpace(configuredPath) && Path.IsPathFullyQualified(configuredPath))
            return Path.GetFullPath(configuredPath);

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            throw new InvalidOperationException("Local application data is unavailable.");
        return Path.Combine(localAppData, "DeveloperControlCenter", "logs", "launcher-startup.jsonl");
    }
}
