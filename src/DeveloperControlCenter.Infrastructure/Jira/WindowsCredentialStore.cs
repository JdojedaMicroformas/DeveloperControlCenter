using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DeveloperControlCenter.Application.Jira;

namespace DeveloperControlCenter.Infrastructure.Jira;

public sealed class WindowsCredentialStore : IJiraCredentialStore
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const string TargetPrefix = "DeveloperControlCenter:Jira:";

    public Task StoreAsync(Guid connectionId, string token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); EnsureWindows();
        var bytes = Encoding.UTF8.GetBytes(token);
        if (bytes.Length is 0 or > 4096) throw new ArgumentException("Jira API token is outside the allowed size.");
        var target = Marshal.StringToCoTaskMemUni(TargetPrefix + connectionId.ToString("N"));
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeCredential { Type = GenericCredential, TargetName = target, CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = PersistLocalMachine, UserName = Marshal.StringToCoTaskMemUni("Jira API token") };
            try { if (!CredWrite(ref credential, 0)) throw new InvalidOperationException("Windows Credential Manager could not store the Jira token."); }
            finally { Marshal.FreeCoTaskMem(credential.UserName); }
        }
        catch (DllNotFoundException ex) { throw new PlatformNotSupportedException("Windows Credential Manager is unavailable on this platform.", ex); }
        catch (EntryPointNotFoundException ex) { throw new PlatformNotSupportedException("Windows Credential Manager is unavailable on this platform.", ex); }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Marshal.Copy(new byte[Math.Min(bytes.Length, 4096)], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob); Marshal.FreeCoTaskMem(target);
        }
        return Task.CompletedTask;
    }

    public Task<string?> ReadAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); EnsureWindows();
        if (!CredRead(TargetPrefix + connectionId.ToString("N"), GenericCredential, 0, out var pointer)) return Task.FromResult<string?>(null);
        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (credential.CredentialBlobSize is 0 or > 4096 || credential.CredentialBlob == IntPtr.Zero) return Task.FromResult<string?>(null);
            var bytes = new byte[(int)credential.CredentialBlobSize]; Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            try { return Task.FromResult<string?>(Encoding.UTF8.GetString(bytes)); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { CredFree(pointer); }
    }

    public Task DeleteAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); EnsureWindows();
        _ = CredDelete(TargetPrefix + connectionId.ToString("N"), GenericCredential, 0);
        return Task.CompletedTask;
    }

    private static void EnsureWindows() { if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Jira credentials are stored in the current Windows user's Credential Manager."); }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags; public uint Type; public IntPtr TargetName; public IntPtr Comment; public long LastWritten; public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist; public uint AttributeCount; public IntPtr Attributes; public IntPtr TargetAlias; public IntPtr UserName;
    }

    [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWrite(ref NativeCredential credential, uint flags);
    [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("Advapi32.dll", SetLastError = false)] private static extern void CredFree(IntPtr credential);
}
