using System.Diagnostics;
using DeveloperControlCenter.Application.Inventory;

namespace DeveloperControlCenter.Infrastructure.Inventory;

public sealed class LocalRepositoryFolderOpener : IRepositoryFolderOpener
{
    public Task OpenAsync(string path, CancellationToken cancellationToken) =>
        OpenAsync(path, RepositoryOpenTarget.Explorer, cancellationToken);

    public Task OpenAsync(string path, RepositoryOpenTarget target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("La apertura de carpetas está disponible en Windows.");
        }

        var fullPath = Path.GetFullPath(path);
        var startInfo = target switch
        {
            RepositoryOpenTarget.Explorer => BuildExplorerStartInfo(fullPath),
            RepositoryOpenTarget.VsCode => BuildVsCodeStartInfo(fullPath),
            RepositoryOpenTarget.Terminal => BuildTerminalStartInfo(fullPath),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Destino de apertura no soportado."),
        };

        Process.Start(startInfo)?.Dispose();
        return Task.CompletedTask;
    }

    private static ProcessStartInfo BuildExplorerStartInfo(string fullPath)
    {
        var startInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        startInfo.ArgumentList.Add(fullPath);
        return startInfo;
    }

    private static ProcessStartInfo BuildVsCodeStartInfo(string fullPath)
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft VS Code", "Code.exe"),
        };

        var executable = candidates.FirstOrDefault(File.Exists) ?? FindOnPath("Code.exe") ?? FindOnPath("code.cmd");
        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new InvalidOperationException("VS Code no se encontró instalado en este equipo.");
        }

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase),
        };
        startInfo.ArgumentList.Add(fullPath);
        return startInfo;
    }

    private static ProcessStartInfo BuildTerminalStartInfo(string fullPath)
    {
        var windowsAppsWt = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft",
            "WindowsApps",
            "wt.exe");

        var wtExecutable = File.Exists(windowsAppsWt) ? windowsAppsWt : FindOnPath("wt.exe");
        if (!string.IsNullOrWhiteSpace(wtExecutable))
        {
            var wtInfo = new ProcessStartInfo(wtExecutable) { UseShellExecute = false };
            wtInfo.ArgumentList.Add("-d");
            wtInfo.ArgumentList.Add(fullPath);
            return wtInfo;
        }

        return new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = fullPath,
            UseShellExecute = true,
        };
    }

    private static string? FindOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(rawDir, fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }
}
