using System.Security.Cryptography;
using DeveloperControlCenter.Application.SqlScripts;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.SqlScripts;

public sealed class LocalSqlScriptSourceReader(IDbContextFactory<ControlCenterDbContext> contextFactory) : ISqlScriptSourceReader
{
    private const long MaximumScriptBytes = 10 * 1024 * 1024;

    public async Task<SqlScriptSourceSnapshot> ReadAsync(Guid repositoryId, string relativePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath) || relativePath.Contains(':') ||
            relativePath.Contains('\0') || relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Any(x => x is "." or ".."))
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The SQL script path must be a safe relative path.");

        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var repository = await db.Repositories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == repositoryId, ct);
        if (repository is null)
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The catalogued repository was not found.");

        string repoPath;
        try { repoPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository.Path)); }
        catch { throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The catalogued repository path is invalid."); }
        if (repoPath.StartsWith("\\\\", StringComparison.Ordinal))
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "Network repositories are not supported for SQL script scans.");

        var scanRoots = await db.ScanRoots.AsNoTracking().Where(x => x.IsAccessible).Select(x => x.Path).ToListAsync(ct);
        string? authorizedRootPath = null;
        foreach (var configuredRoot in scanRoots)
        {
            try
            {
                var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuredRoot));
                if (IsWithin(rootPath, repoPath) && (authorizedRootPath is null || rootPath.Length > authorizedRootPath.Length)) authorizedRootPath = rootPath;
            }
            catch { }
        }
        if (authorizedRootPath is null)
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The repository is not under an accessible inventoried root.");

        var fullPath = Path.GetFullPath(Path.Combine(repoPath, relativePath));
        if (!IsWithin(repoPath, fullPath) || !string.Equals(Path.GetExtension(fullPath), ".sql", StringComparison.OrdinalIgnoreCase))
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The SQL script must be a .sql file inside the catalogued repository.");

        try
        {
            EnsureNoReparsePoints(authorizedRootPath, fullPath);
            var info = new FileInfo(fullPath);
            if (!info.Exists) throw new FileNotFoundException();
            if (info.Length > MaximumScriptBytes)
                throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The SQL script exceeds the 10 MiB scan limit.");

            await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            var prefix = new byte[4];
            var prefixLength = 0;
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), ct)) > 0)
            {
                total += read;
                if (total > MaximumScriptBytes)
                    throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The SQL script exceeds the 10 MiB scan limit.");
                if (prefixLength < prefix.Length)
                {
                    var copy = Math.Min(prefix.Length - prefixLength, read);
                    buffer.AsSpan(0, copy).CopyTo(prefix.AsSpan(prefixLength));
                    prefixLength += copy;
                }
                hash.AppendData(buffer, 0, read);
            }
            return new SqlScriptSourceSnapshot(Convert.ToHexString(hash.GetHashAndReset()), total, DetectEncoding(prefix.AsSpan(0, prefixLength)));
        }
        catch (SqlScriptSourceReadException) { throw; }
        catch (FileNotFoundException)
        {
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Missing, "The catalogued SQL script file is missing.");
        }
        catch (DirectoryNotFoundException)
        {
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Missing, "The catalogued SQL script file is missing.");
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            throw new SqlScriptSourceReadException(SqlScriptSourceState.Unavailable, "The SQL script could not be read safely.");
        }
    }

    private static bool IsWithin(string parent, string candidate)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static void EnsureNoReparsePoints(string repositoryPath, string filePath)
    {
        var volumeRoot = Path.GetPathRoot(repositoryPath) ?? throw new DirectoryNotFoundException();
        var relative = Path.GetRelativePath(volumeRoot, filePath);
        var current = volumeRoot;
        RejectReparsePoint(current);
        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            if (i < segments.Length - 1 && !Directory.Exists(current)) throw new DirectoryNotFoundException();
            if (File.Exists(current) || Directory.Exists(current)) RejectReparsePoint(current);
        }
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Reparse points are not followed by SQL script scans.");
    }

    private static string DetectEncoding(ReadOnlySpan<byte> prefix)
    {
        if (prefix.Length >= 3 && prefix[0] == 0xEF && prefix[1] == 0xBB && prefix[2] == 0xBF) return "UTF-8 BOM";
        if (prefix.Length >= 2 && prefix[0] == 0xFF && prefix[1] == 0xFE) return "UTF-16 LE";
        if (prefix.Length >= 2 && prefix[0] == 0xFE && prefix[1] == 0xFF) return "UTF-16 BE";
        return "UTF-8 (assumed)";
    }
}
