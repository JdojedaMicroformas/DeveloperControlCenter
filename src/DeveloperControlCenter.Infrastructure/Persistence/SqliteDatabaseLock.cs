using System.Security.Cryptography;
using System.Text;

namespace DeveloperControlCenter.Infrastructure.Persistence;

/// <summary>Exclusive process-wide lease for one canonical SQLite database path.</summary>
public sealed class SqliteDatabaseLock : IDisposable
{
    private FileStream? _handle;

    private SqliteDatabaseLock(FileStream handle) => _handle = handle;

    public static SqliteDatabaseLock Acquire(SqliteDatabaseLocation location)
    {
        var lockPath = GetLockFilePath(location);
        try
        {
            SqliteDatabasePathResolver.EnsureNoReparsePoints(lockPath);
            var handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new SqliteDatabaseLock(handle);
        }
        catch (IOException exception)
        {
            throw new SqliteDatabaseLockException("Another Developer Control Center instance already owns this database.", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new SqliteDatabaseLockException("The database lock cannot be acquired due to access restrictions.", exception);
        }
    }

    public static string GetLockFilePath(SqliteDatabaseLocation location)
    {
        var canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location.AbsolutePath));
        SqliteDatabasePathResolver.EnsureNoReparsePoints(canonical);
        var pathKey = OperatingSystem.IsWindows() ? canonical.ToUpperInvariant() : canonical;
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pathKey)));
        return canonical + ".dcc-" + digest + ".lock";
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _handle, null)?.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class SqliteDatabaseLockException(string message, Exception innerException) : Exception(message, innerException);
