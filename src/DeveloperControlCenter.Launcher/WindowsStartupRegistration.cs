using Microsoft.Win32;

namespace DeveloperControlCenter.Launcher;

internal static class WindowsStartupRegistration
{
    public const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RegistryValueName = "DeveloperControlCenter";
    public const string TrayArgument = "--tray";

    public static string BuildCommand(string executablePath)
    {
        var normalized = Path.GetFullPath(executablePath);
        return $"\"{normalized}\" {TrayArgument}";
    }

    public static bool MatchesCommand(string? registeredValue, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(registeredValue))
            return false;

        var trimmed = registeredValue.Trim();
        string registeredPath;
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote <= 1) return false;
            registeredPath = trimmed[1..endQuote];
        }
        else
        {
            var firstSpace = trimmed.IndexOf(' ');
            registeredPath = firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(registeredPath),
                Path.GetFullPath(executablePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    public static bool IsEnabled(string executablePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(executablePath))
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: false);
            var current = key?.GetValue(RegistryValueName) as string;
            return MatchesCommand(current, executablePath);
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySetEnabled(string executablePath, bool enabled)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(executablePath))
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunRegistrySubKey, writable: true);
            if (key is null) return false;

            if (enabled)
            {
                key.SetValue(RegistryValueName, BuildCommand(executablePath), RegistryValueKind.String);
            }
            else if (key.GetValue(RegistryValueName) is not null)
            {
                key.DeleteValue(RegistryValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
