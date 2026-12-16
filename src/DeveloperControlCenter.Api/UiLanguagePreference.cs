using DeveloperControlCenter.Infrastructure.Persistence;

namespace DeveloperControlCenter.Api;

public sealed class UiLanguagePreference
{
    private readonly string _path;
    private readonly object _gate = new();
    private string? _language;

    public UiLanguagePreference(SqliteDatabaseLocation location)
    {
        _path = location.AbsolutePath + ".ui-language";
        try
        {
            SqliteDatabasePathResolver.EnsureNoReparsePoints(_path);
            using var input = File.OpenRead(_path);
            if (input.Length == 2)
            {
                var language = $"{(char)input.ReadByte()}{(char)input.ReadByte()}";
                if (IsSupported(language)) _language = language;
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            // A missing or unavailable preference does not prevent DCC from starting.
        }
    }

    public string? Language
    {
        get { lock (_gate) return _language; }
    }

    public static bool IsSupported(string? language) => language is "es" or "en";

    internal bool TrySave(string language)
    {
        lock (_gate)
        {
            if (_language == language) return true;
            var staging = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                SqliteDatabasePathResolver.EnsureNoReparsePoints(_path);
                using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(System.Text.Encoding.ASCII.GetBytes(language));
                }
                File.Move(staging, _path, overwrite: true);
                _language = language;
                return true;
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                try { File.Delete(staging); }
                catch (Exception cleanupError) when (IsStorageError(cleanupError)) { }
                return false;
            }
        }
    }

    private static bool IsStorageError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SqliteDatabaseConfigurationException;
}
