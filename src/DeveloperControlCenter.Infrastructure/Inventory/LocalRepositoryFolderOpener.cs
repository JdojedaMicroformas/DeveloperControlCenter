using System.Diagnostics;
using DeveloperControlCenter.Application.Inventory;

namespace DeveloperControlCenter.Infrastructure.Inventory;

public sealed class LocalRepositoryFolderOpener : IRepositoryFolderOpener
{
    public Task OpenAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("La apertura de carpetas está disponible en Windows.");
        }

        var startInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        startInfo.ArgumentList.Add(Path.GetFullPath(path));
        Process.Start(startInfo)?.Dispose();
        return Task.CompletedTask;
    }
}
