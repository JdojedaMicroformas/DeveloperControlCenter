using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.Inventory;

public sealed record RepositorySnapshot(
    string Path,
    string? RemoteUrl,
    string? CurrentBranch,
    string? LastCommitSha,
    string? LastCommitMessage,
    DateTimeOffset? LastCommitAtUtc,
    RepositoryStatus Status,
    RepositoryKind Kind,
    IReadOnlyList<string> Technologies,
    IReadOnlyList<RepositoryRemoteSnapshot>? Remotes = null);

public sealed record RepositoryRemoteSnapshot(string Name, string Url, bool IsFetch, bool IsPush);

public sealed record ScanIssue(string Path, string Message);

public sealed record DiscoveryResult(
    bool RootAccessible,
    IReadOnlyList<RepositorySnapshot> Repositories,
    IReadOnlyList<ScanIssue> Issues);

public interface IRepositoryDiscovery
{
    Task<DiscoveryResult> ScanAsync(ScanRoot root, CancellationToken cancellationToken);
}

public sealed record ScanJob(Guid Id, Guid RootId, string Status, int RepositoriesFound, IReadOnlyList<ScanIssue> Issues, DateTimeOffset StartedAtUtc, DateTimeOffset? CompletedAtUtc);
