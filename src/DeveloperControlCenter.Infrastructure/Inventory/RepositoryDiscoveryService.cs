using System.Diagnostics;
using System.Text.Json;
using System.Globalization;
using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.Inventory;

public sealed class RepositoryDiscoveryService : IRepositoryDiscovery
{
    private static readonly HashSet<string> IgnoredDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", ".vs", "dist", "build", "target", ".next"
    };

    public async Task<DiscoveryResult> ScanAsync(ScanRoot root, CancellationToken cancellationToken)
    {
        var repositories = new List<RepositorySnapshot>();
        var issues = new List<ScanIssue>();
        var rootPath = Normalize(root.Path);
        if (IsNetworkPath(rootPath))
        {
            return new DiscoveryResult(false, repositories, [new ScanIssue(rootPath, "Las rutas de red quedan fuera del inventario local.")]);
        }
        if (!Directory.Exists(rootPath))
        {
            return new DiscoveryResult(false, repositories, [new ScanIssue(rootPath, "La carpeta raíz no existe o no es accesible.")]);
        }

        try
        {
            if ((File.GetAttributes(rootPath) & FileAttributes.ReparsePoint) != 0)
            {
                return new DiscoveryResult(false, repositories, [new ScanIssue(rootPath, "La carpeta raíz es un enlace o junction; configura directamente su destino autorizado.")]);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new DiscoveryResult(false, repositories, [new ScanIssue(rootPath, exception.Message)]);
        }

        var pending = new Stack<(string Path, int Depth)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pending.Push((rootPath, 0));
        visited.Add(rootPath);
        var directoryLimit = ScanLimits.ClampDirectoryLimit(root.MaxDirectories);

        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (IsRepository(current.Path))
                {
                    repositories.Add(await ReadRepositoryAsync(current.Path, cancellationToken));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
            {
                issues.Add(new ScanIssue(current.Path, exception.Message));
            }

            if (current.Depth >= ScanLimits.ClampDepth(root.MaxDepth))
            {
                continue;
            }

            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(current.Path).ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                issues.Add(new ScanIssue(current.Path, exception.Message));
                continue;
            }

            var reachedLimit = false;
            foreach (var child in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var directoryName = Path.GetFileName(child);
                if (IgnoredDirectoryNames.Contains(directoryName))
                {
                    continue;
                }

                try
                {
                    var attributes = File.GetAttributes(child);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        if (!root.FollowLinks)
                        {
                            continue;
                        }

                        var target = new DirectoryInfo(child).ResolveLinkTarget(returnFinalTarget: true)?.FullName;
                        if (target is null || !IsWithin(rootPath, Normalize(target)))
                        {
                            issues.Add(new ScanIssue(child, "El enlace apunta fuera de la carpeta raíz autorizada."));
                            continue;
                        }

                        var normalizedTarget = Normalize(target);
                        if (!visited.Add(normalizedTarget))
                        {
                            continue;
                        }

                        if (visited.Count > directoryLimit)
                        {
                            visited.Remove(normalizedTarget);
                            issues.Add(new ScanIssue(child, $"Se alcanzó el límite de {directoryLimit} carpetas configurado para el escaneo."));
                            reachedLimit = true;
                            break;
                        }

                        pending.Push((normalizedTarget, current.Depth + 1));
                        continue;
                    }

                    var normalizedChild = Normalize(child);
                    if (visited.Add(normalizedChild))
                    {
                        if (visited.Count > directoryLimit)
                        {
                            visited.Remove(normalizedChild);
                            issues.Add(new ScanIssue(child, $"Se alcanzó el límite de {directoryLimit} carpetas configurado para el escaneo."));
                            reachedLimit = true;
                            break;
                        }
                        pending.Push((normalizedChild, current.Depth + 1));
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    issues.Add(new ScanIssue(child, exception.Message));
                }
            }
            if (reachedLimit) break;
        }

        return new DiscoveryResult(true, repositories, issues);
    }

    private static bool IsRepository(string path)
    {
        var gitEntry = Path.Combine(path, ".git");
        try
        {
            var attributes = File.GetAttributes(gitEntry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
            return (attributes & FileAttributes.Directory) != 0 || File.Exists(gitEntry);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static async Task<RepositorySnapshot> ReadRepositoryAsync(string path, CancellationToken cancellationToken)
    {
        var topLevel = await GitAsync(path, ["rev-parse", "--show-toplevel"], cancellationToken);
        if (topLevel.ExitCode != 0)
        {
            throw new InvalidOperationException(topLevel.StandardError.Trim());
        }

        var repositoryPath = Normalize(topLevel.StandardOutput.Trim());
        if (!string.Equals(repositoryPath, Normalize(path), StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Git informó una raíz distinta a la carpeta descubierta; se omite para no registrar rutas fuera del ámbito.");
        }
        var remoteList = await GitAsync(repositoryPath, ["remote", "-v"], cancellationToken);
        if (remoteList.ExitCode != 0)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(remoteList.StandardError) ? "No se pudieron leer los remotos de Git." : remoteList.StandardError.Trim());
        }
        var remotes = remoteList.StandardOutput.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length >= 2)
            .Select(parts =>
            {
                var descriptor = parts[1].Trim();
                var isFetch = descriptor.EndsWith(" (fetch)", StringComparison.Ordinal);
                var isPush = descriptor.EndsWith(" (push)", StringComparison.Ordinal);
                var url = isFetch || isPush ? descriptor[..descriptor.LastIndexOf(" (", StringComparison.Ordinal)] : descriptor;
                return new RepositoryRemoteSnapshot(parts[0].Trim(), SanitizeRemote(url), isFetch, isPush);
            })
            .GroupBy(remote => (remote.Name, remote.Url))
            .Select(group => new RepositoryRemoteSnapshot(group.Key.Name, group.Key.Url, group.Any(remote => remote.IsFetch), group.Any(remote => remote.IsPush)))
            .ToArray();
        var remoteUrl = remotes.FirstOrDefault(remote => remote.Name.Equals("origin", StringComparison.OrdinalIgnoreCase))?.Url
                        ?? remotes.FirstOrDefault()?.Url;

        var branch = await GitAsync(repositoryPath, ["branch", "--show-current"], cancellationToken);
        var commit = await GitAsync(repositoryPath, ["log", "-1", "--format=%H%n%s%n%cI"], cancellationToken);
        string? sha = null;
        string? message = null;
        DateTimeOffset? commitAt = null;
        if (commit.ExitCode == 0)
        {
            var lines = commit.StandardOutput.Split(["\r\n", "\n"], StringSplitOptions.None);
            sha = lines.ElementAtOrDefault(0);
            message = lines.ElementAtOrDefault(1);
            if (DateTimeOffset.TryParse(lines.ElementAtOrDefault(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedDate))
            {
                commitAt = parsedDate;
            }
        }

        var status = await GitAsync(repositoryPath, ["status", "--porcelain=v1", "--untracked-files=normal", "--ignore-submodules=all"], cancellationToken);
        if (status.ExitCode != 0)
        {
            throw new InvalidOperationException(status.StandardError.Trim());
        }

        var gitDirectories = await GitAsync(repositoryPath, ["rev-parse", "--absolute-git-dir", "--path-format=absolute", "--git-common-dir"], cancellationToken);
        var directoryLines = gitDirectories.StandardOutput.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var kind = gitDirectories.ExitCode == 0 && directoryLines.Length >= 2 &&
                   !string.Equals(Normalize(directoryLines[0]), Normalize(directoryLines[1]), StringComparison.OrdinalIgnoreCase)
            ? RepositoryKind.Worktree
            : RepositoryKind.Normal;

        return new RepositorySnapshot(
            repositoryPath,
            remoteUrl is null ? null : SanitizeRemote(remoteUrl),
            NullIfEmpty(branch.StandardOutput.Trim()),
            NullIfEmpty(sha),
            NullIfEmpty(message),
            commitAt,
            string.IsNullOrWhiteSpace(status.StandardOutput) ? RepositoryStatus.Clean : RepositoryStatus.Dirty,
            kind,
            await DetectTechnologiesAsync(repositoryPath, cancellationToken), remotes);
    }

    private static async Task<GitResult> GitAsync(string path, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = path,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("core.fsmonitor=false");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("core.pager=cat");
        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(path);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("No se pudo iniciar Git.");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return new GitResult(process.ExitCode, await outputTask, await errorTask);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (!cancellationToken.IsCancellationRequested) throw new TimeoutException($"Git excedió el tiempo límite en {path}.");
            throw;
        }
    }

    private static async Task<IReadOnlyList<string>> DetectTechnologiesAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = Directory.EnumerateFiles(repositoryPath, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var technologies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (files.Any(name => name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || name.Equals("global.json", StringComparison.OrdinalIgnoreCase))) technologies.Add(".NET");
        if (files.Contains("package.json")) technologies.Add("Node.js");
        if (files.Contains("vite.config.ts") || files.Contains("vite.config.js")) technologies.Add("Vite");
        if (files.Contains("pyproject.toml") || files.Contains("requirements.txt")) technologies.Add("Python");
        if (files.Contains("go.mod")) technologies.Add("Go");
        if (files.Contains("Cargo.toml")) technologies.Add("Rust");
        if (files.Contains("pom.xml") || files.Contains("build.gradle") || files.Contains("build.gradle.kts")) technologies.Add("Java");
        if (files.Contains("Dockerfile") || files.Contains("docker-compose.yml") || files.Contains("compose.yaml")) technologies.Add("Docker");
        if (files.Any(name => name.EndsWith(".sqlproj", StringComparison.OrdinalIgnoreCase))) technologies.Add("SQL Server");

        var packageJson = Path.Combine(repositoryPath, "package.json");
        if (File.Exists(packageJson))
        {
            try
            {
                await using var stream = File.OpenRead(packageJson);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (ContainsReact(document.RootElement)) technologies.Add("React");
            }
            catch (JsonException)
            {
                // Invalid project metadata does not stop repository discovery.
            }
            catch (IOException)
            {
                // Inaccessible metadata is ignored without executing or changing it.
            }
        }

        return technologies.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool ContainsReact(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return false;
        foreach (var section in new[] { "dependencies", "devDependencies", "peerDependencies" })
        {
            if (root.TryGetProperty(section, out var dependencies) && dependencies.ValueKind == JsonValueKind.Object && dependencies.TryGetProperty("react", out _))
            {
                return true;
            }
        }
        return false;
    }

    private static string SanitizeRemote(string remote)
    {
        if (!Uri.TryCreate(remote, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "ssh")) return remote;
        var builder = new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty, Fragment = string.Empty };
        if (!string.IsNullOrEmpty(builder.Query))
        {
            var safeQuery = builder.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(item => !item.Split('=', 2)[0].Contains("token", StringComparison.OrdinalIgnoreCase) &&
                               !item.Split('=', 2)[0].Contains("password", StringComparison.OrdinalIgnoreCase) &&
                               !item.Split('=', 2)[0].Contains("secret", StringComparison.OrdinalIgnoreCase) &&
                               !item.Split('=', 2)[0].Contains("key", StringComparison.OrdinalIgnoreCase));
            builder.Query = string.Join('&', safeQuery);
        }
        return builder.Uri.AbsoluteUri.TrimEnd('/');
    }

    private static bool IsWithin(string root, string candidate)
    {
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return string.Equals(root, candidate, StringComparison.OrdinalIgnoreCase) || candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNetworkPath(string path) => path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private sealed record GitResult(int ExitCode, string StandardOutput, string StandardError);
}
