using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeveloperControlCenter.Launcher;

internal static class LauncherIdentity
{
    public const string LocalUrl = "http://127.0.0.1:5191/";
    public const int Port = 5191;

    public static (string MutexName, string PipeName) CreateNames()
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("The current Windows user could not be identified.");
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)));
        return ($"Local\\DeveloperControlCenter-{digest}", $"DeveloperControlCenter-{digest}");
    }
}

internal sealed class InstanceMutexLease : IDisposable
{
    private readonly Mutex _mutex;
    private bool _ownsMutex;

    private InstanceMutexLease(Mutex mutex)
    {
        _mutex = mutex;
        _ownsMutex = true;
    }

    public static bool TryAcquire(string name, out InstanceMutexLease? lease)
    {
        var mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            try
            {
                if (!mutex.WaitOne(0))
                {
                    mutex.Dispose();
                    lease = null;
                    return false;
                }
            }
            catch (AbandonedMutexException)
            {
                // Ownership transfers to this process when the previous launcher terminated unexpectedly.
            }
            lease = new InstanceMutexLease(mutex);
            return true;
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_ownsMutex)
        {
            _ownsMutex = false;
            try { _mutex.ReleaseMutex(); }
            finally { _mutex.Dispose(); }
        }
    }
}

internal enum ExistingInstanceResult
{
    VerifiedAndOpened,
    UnavailableOrUnverified
}

internal static class ExistingInstanceClient
{
    public static async Task<ExistingInstanceResult> TryOpenAsync(string pipeName, string expectedLauncherPath)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await pipe.ConnectAsync(timeout.Token);

            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid))
                return ExistingInstanceResult.UnavailableOrUnverified;
            using var serverProcess = Process.GetProcessById(checked((int)serverPid));
            var serverPath = serverProcess.MainModule?.FileName;
            if (!PathsEqual(serverPath, expectedLauncherPath))
                return ExistingInstanceResult.UnavailableOrUnverified;

            var challenge = Guid.NewGuid().ToString("N");
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            await writer.WriteLineAsync($"OPEN|{challenge}");
            var response = await reader.ReadLineAsync(timeout.Token);
            var parts = response?.Split('|');
            if (parts is not { Length: 5 } || parts[0] != "READY" || parts[1] != challenge ||
                !int.TryParse(parts[2], out var reportedPid) || reportedPid != (int)serverPid ||
                !Guid.TryParseExact(parts[3], "N", out _) || !parts[4].Equals(LauncherIdentity.LocalUrl, StringComparison.Ordinal))
                return ExistingInstanceResult.UnavailableOrUnverified;

            return ExistingInstanceResult.VerifiedAndOpened;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            return ExistingInstanceResult.UnavailableOrUnverified;
        }
    }

    private static bool PathsEqual(string? left, string right)
    {
        if (left is null) return false;
        try { return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase); }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}

internal sealed class InstancePipeServer(string pipeName, Action openBrowser)
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Guid _instanceId = Guid.NewGuid();
    private Task? _runTask;

    public void Start() => _runTask = ServeAsync(_shutdown.Token);

    public async Task StopAsync()
    {
        _shutdown.Cancel();
        if (_runTask is not null)
        {
            try { await _runTask.WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (Exception exception) when (exception is OperationCanceledException or TimeoutException or IOException) { }
        }
        _shutdown.Dispose();
    }

    private async Task ServeAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken);
                using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var request = await reader.ReadLineAsync(cancellationToken);
                var parts = request?.Split('|');
                if (parts is not { Length: 2 } || parts[0] != "OPEN" || !Guid.TryParseExact(parts[1], "N", out _))
                    continue;

                openBrowser();
                await writer.WriteLineAsync($"READY|{parts[1]}|{Environment.ProcessId}|{_instanceId:N}|{LauncherIdentity.LocalUrl}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                // A disconnected same-user client is isolated to its own pipe instance.
            }
        }
    }
}
