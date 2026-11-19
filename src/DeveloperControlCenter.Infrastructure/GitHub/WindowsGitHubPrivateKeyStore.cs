using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DeveloperControlCenter.Application.GitHub;

namespace DeveloperControlCenter.Infrastructure.GitHub;

public sealed class WindowsGitHubPrivateKeyStore : IGitHubPrivateKeyStore
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const string TargetPrefix = "DeveloperControlCenter:GitHubApp:";

    public Task StoreAsync(Guid installationId, string privateKeyPem, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); EnsureWindows();
        var bytes = Encoding.UTF8.GetBytes(privateKeyPem);
        if (bytes.Length is < 100 or > 16_384) throw new ArgumentException("La clave privada está fuera del tamaño permitido.");
        var target = Marshal.StringToCoTaskMemUni(TargetPrefix + installationId.ToString("N"));
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeCredential { Type = GenericCredential, TargetName = target, CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = PersistLocalMachine, UserName = Marshal.StringToCoTaskMemUni("GitHub App private key") };
            try { if (!CredWrite(ref credential, 0)) throw new InvalidOperationException("Windows Credential Manager no pudo guardar la clave privada."); }
            finally { Marshal.FreeCoTaskMem(credential.UserName); }
        }
        catch (DllNotFoundException ex) { throw new PlatformNotSupportedException("Windows Credential Manager no está disponible.", ex); }
        catch (EntryPointNotFoundException ex) { throw new PlatformNotSupportedException("Windows Credential Manager no está disponible.", ex); }
        finally { CryptographicOperations.ZeroMemory(bytes); Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length); Marshal.FreeHGlobal(blob); Marshal.FreeCoTaskMem(target); }
        return Task.CompletedTask;
    }

    public Task<string?> ReadAsync(Guid installationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); EnsureWindows();
        if (!CredRead(TargetPrefix + installationId.ToString("N"), GenericCredential, 0, out var pointer)) return Task.FromResult<string?>(null);
        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (credential.CredentialBlobSize is < 100 or > 16_384 || credential.CredentialBlob == IntPtr.Zero) return Task.FromResult<string?>(null);
            var bytes = new byte[(int)credential.CredentialBlobSize]; Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            try { return Task.FromResult<string?>(Encoding.UTF8.GetString(bytes)); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { CredFree(pointer); }
    }

    public Task DeleteAsync(Guid installationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); EnsureWindows(); _ = CredDelete(TargetPrefix + installationId.ToString("N"), GenericCredential, 0); return Task.CompletedTask;
    }

    private static void EnsureWindows() { if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Las claves de GitHub App se guardan en Windows Credential Manager."); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential { public uint Flags; public uint Type; public IntPtr TargetName; public IntPtr Comment; public long LastWritten; public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist; public uint AttributeCount; public IntPtr Attributes; public IntPtr TargetAlias; public IntPtr UserName; }
    [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWrite(ref NativeCredential credential, uint flags);
    [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredRead(string target, uint type, uint flags, out IntPtr pointer);
    [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("Advapi32.dll", SetLastError = false)] private static extern void CredFree(IntPtr pointer);
}

public static class GitHubAppJwt
{
    public static string Create(long appId, string privateKeyPem, DateTimeOffset now)
    {
        if (appId <= 0) throw new ArgumentOutOfRangeException(nameof(appId));
        using var rsa = RSA.Create();
        try { rsa.ImportFromPem(privateKeyPem); }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException) { throw new ArgumentException("La clave privada RSA no es válida.", nameof(privateKeyPem), exception); }
        var issuedAt = now.AddSeconds(-60).ToUnixTimeSeconds();
        var expiresAt = now.AddMinutes(9).ToUnixTimeSeconds();
        var header = Base64Url(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var payload = Base64Url(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { iat = issuedAt, exp = expiresAt, iss = appId.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
        var unsigned = $"{header}.{payload}";
        return $"{unsigned}.{Base64Url(rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
