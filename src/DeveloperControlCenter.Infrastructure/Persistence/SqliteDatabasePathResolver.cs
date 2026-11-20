using Microsoft.Data.Sqlite;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed record SqliteDatabaseLocation(string Profile, string AbsolutePath, string ConnectionString);

public sealed class SqliteDatabaseConfigurationException(string message) : Exception(message);

public static class SqliteDatabasePathResolver
{
    public static SqliteDatabaseLocation Resolve(
        string? profile,
        string environmentName,
        string contentRootPath,
        string? personalPath = null,
        string? developmentPath = null,
        string? testingPath = null,
        string? testingRoot = null,
        string? localApplicationDataPath = null,
        string? temporaryPath = null)
    {
        if (string.IsNullOrWhiteSpace(profile))
            throw new SqliteDatabaseConfigurationException("Database:Profile must be explicitly set to Personal, Development, or Testing.");

        var normalizedProfile = profile.Trim();
        if (!normalizedProfile.Equals("Personal", StringComparison.OrdinalIgnoreCase) &&
            !normalizedProfile.Equals("Development", StringComparison.OrdinalIgnoreCase) &&
            !normalizedProfile.Equals("Testing", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("Database:Profile must be Personal, Development, or Testing.");

        var canonicalContentRoot = GetAbsolutePath(contentRootPath, "The application content root must be absolute.");
        var localAppData = localApplicationDataPath ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData) || !Path.IsPathFullyQualified(localAppData))
            throw new SqliteDatabaseConfigurationException("Local application data is unavailable; configure an absolute Database:PersonalPath.");

        var resolvedPersonalPath = ResolveAbsoluteOverrideOrDefault(
            personalPath,
            Path.Combine(localAppData, "DeveloperControlCenter", "personal.db"),
            "Database:PersonalPath");
        var resolvedDevelopmentPath = ResolveContentRootPath(
            developmentPath,
            Path.Combine(canonicalContentRoot, "developer-control-center.db"),
            canonicalContentRoot);

        EnsurePathsAreDistinct(resolvedPersonalPath, resolvedDevelopmentPath);

        if (environmentName.Equals("Testing", StringComparison.OrdinalIgnoreCase) &&
            !normalizedProfile.Equals("Testing", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("The Testing environment requires Database:Profile=Testing.");
        if (environmentName.Equals("Development", StringComparison.OrdinalIgnoreCase) &&
            !normalizedProfile.Equals("Development", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("The Development environment requires Database:Profile=Development.");
        if (environmentName.Equals("Production", StringComparison.OrdinalIgnoreCase) &&
            !normalizedProfile.Equals("Personal", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("The Production environment requires Database:Profile=Personal.");
        if (normalizedProfile.Equals("Personal", StringComparison.OrdinalIgnoreCase) &&
            !environmentName.Equals("Production", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("The Personal database profile is only allowed in the Production environment.");

        if (normalizedProfile.Equals("Personal", StringComparison.OrdinalIgnoreCase))
            return CreateLocation(normalizedProfile, resolvedPersonalPath, pooling: true);

        if (normalizedProfile.Equals("Development", StringComparison.OrdinalIgnoreCase))
            return CreateLocation(normalizedProfile, resolvedDevelopmentPath, pooling: true);

        if (!environmentName.Equals("Testing", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("Database:Profile=Testing is only allowed in the Testing host environment.");

        if (string.IsNullOrWhiteSpace(testingPath) || !Path.IsPathFullyQualified(testingPath))
            throw new SqliteDatabaseConfigurationException("Testing requires an explicit absolute Database:TestingPath.");
        if (string.IsNullOrWhiteSpace(testingRoot) || !Path.IsPathFullyQualified(testingRoot))
            throw new SqliteDatabaseConfigurationException("Testing requires an explicit absolute Database:TestingRoot.");

        var canonicalTemporaryPath = GetAbsolutePath(temporaryPath ?? Path.GetTempPath(), "The system temporary path must be absolute.");
        var canonicalTestingRoot = GetAbsolutePath(testingRoot, "Database:TestingRoot must be absolute.");
        var canonicalTestingPath = GetAbsolutePath(testingPath, "Database:TestingPath must be absolute.");
        if (PathEquals(canonicalTemporaryPath, canonicalTestingRoot) ||
            !PathEquals(Path.GetDirectoryName(canonicalTestingRoot) ?? string.Empty, canonicalTemporaryPath))
            throw new SqliteDatabaseConfigurationException("Database:TestingRoot must be a unique direct child of the system temporary directory.");
        var rootName = Path.GetFileName(canonicalTestingRoot);
        var separator = rootName.LastIndexOf('-');
        if (separator < 1 || !Guid.TryParseExact(rootName[(separator + 1)..], "N", out _))
            throw new SqliteDatabaseConfigurationException("Database:TestingRoot must have a GUID suffix to identify an exclusive test directory.");
        if (!Directory.Exists(canonicalTestingRoot))
            throw new SqliteDatabaseConfigurationException("Database:TestingRoot must exist before the host starts.");
        if (!IsWithin(canonicalTestingRoot, canonicalTestingPath) || PathEquals(canonicalTestingRoot, canonicalTestingPath))
            throw new SqliteDatabaseConfigurationException("Database:TestingPath must be inside its unique TestingRoot directory.");
        if (Directory.Exists(canonicalTestingPath))
            throw new SqliteDatabaseConfigurationException("Database:TestingPath must identify a file, not a directory.");
        var extension = Path.GetExtension(canonicalTestingPath);
        if (!extension.Equals(".db", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".sqlite", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".sqlite3", StringComparison.OrdinalIgnoreCase))
            throw new SqliteDatabaseConfigurationException("Database:TestingPath must use a .db, .sqlite, or .sqlite3 extension.");

        EnsureNoReparsePoints(canonicalTestingPath);
        EnsurePathsAreDistinct(canonicalTestingPath, resolvedPersonalPath, resolvedDevelopmentPath);
        return CreateLocation(normalizedProfile, canonicalTestingPath, pooling: false);
    }

    public static string ResolveContentRootPath(string? configuredPath, string defaultPath, string contentRootPath)
    {
        var value = string.IsNullOrWhiteSpace(configuredPath) ? defaultPath : configuredPath.Trim();
        var path = Path.IsPathFullyQualified(value) ? value : Path.Combine(contentRootPath, value);
        return GetAbsolutePath(path, "The development database path could not be resolved from the application content root.");
    }

    public static void EnsureNoReparsePoints(string path)
    {
        var absolutePath = GetAbsolutePath(path, "The database path must be absolute.");
        var volumeRoot = Path.GetPathRoot(absolutePath)
            ?? throw new SqliteDatabaseConfigurationException("The database path has no volume root.");
        var relative = Path.GetRelativePath(volumeRoot, absolutePath);
        var current = volumeRoot;
        RejectReparsePointIfPresent(current);
        foreach (var segment in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            RejectReparsePointIfPresent(current);
        }
    }

    private static string ResolveAbsoluteOverrideOrDefault(string? configuredPath, string defaultPath, string settingName)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            return GetAbsolutePath(defaultPath, $"{settingName} default could not be resolved.");
        if (!Path.IsPathFullyQualified(configuredPath))
            throw new SqliteDatabaseConfigurationException($"{settingName} must be an absolute path when configured.");
        return GetAbsolutePath(configuredPath, $"{settingName} is invalid.");
    }

    private static string GetAbsolutePath(string path, string errorMessage)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Path is not fully qualified.");
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new SqliteDatabaseConfigurationException(errorMessage);
        }
    }

    private static SqliteDatabaseLocation CreateLocation(string profile, string absolutePath, bool pooling)
    {
        EnsureNoReparsePoints(absolutePath);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = absolutePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = pooling,
            ForeignKeys = true
        }.ToString();
        return new SqliteDatabaseLocation(profile, absolutePath, connectionString);
    }

    /// <summary>Creates a database parent directory without following pre-existing junctions and verifies that it is writable.</summary>
    public static void PrepareDatabaseDirectory(SqliteDatabaseLocation location)
    {
        var directory = Path.GetDirectoryName(location.AbsolutePath)
            ?? throw new SqliteDatabaseConfigurationException("The SQLite database must have a parent directory.");
        try
        {
            EnsureNoReparsePoints(directory);
            Directory.CreateDirectory(directory);
            EnsureNoReparsePoints(directory);
            var probe = Path.Combine(directory, $".dcc-write-check-{Guid.NewGuid():N}.tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            File.Delete(probe);
            EnsureNoReparsePoints(location.AbsolutePath);
        }
        catch (SqliteDatabaseConfigurationException) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new SqliteDatabaseConfigurationException($"SQLite database directory is unavailable or not writable ({exception.GetType().Name}).");
        }
    }

    private static void EnsurePathsAreDistinct(params string[] paths)
    {
        for (var left = 0; left < paths.Length; left++)
        for (var right = left + 1; right < paths.Length; right++)
            if (PathEquals(paths[left], paths[right]))
                throw new SqliteDatabaseConfigurationException("Personal, Development, and Testing databases must use distinct file paths.");
    }

    private static bool PathEquals(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);

    private static bool IsWithin(string root, string candidate)
    {
        var relative = Path.GetRelativePath(root, candidate);
        return relative != "." && relative != ".." &&
               !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }

    private static void RejectReparsePointIfPresent(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new SqliteDatabaseConfigurationException("SQLite database paths cannot contain symlinks or junctions.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (IOException exception)
        {
            throw new SqliteDatabaseConfigurationException($"Could not validate SQLite path components: {exception.GetType().Name}.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new SqliteDatabaseConfigurationException("Could not validate SQLite path components due to access restrictions.");
        }
    }
}
