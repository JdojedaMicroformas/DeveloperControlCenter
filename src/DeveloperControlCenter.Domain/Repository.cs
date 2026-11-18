namespace DeveloperControlCenter.Domain;

public sealed class Repository
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string Path { get; set; }
    public string? RemoteUrl { get; set; }
    public string? CurrentBranch { get; set; }
    public string? LastCommitSha { get; set; }
    public string? LastCommitMessage { get; set; }
    public DateTimeOffset? LastCommitAtUtc { get; set; }
    public RepositoryStatus Status { get; set; } = RepositoryStatus.Unknown;
    public RepositoryKind Kind { get; set; } = RepositoryKind.Normal;
    public DateTimeOffset? LastScannedAtUtc { get; set; }
    public bool IsAccessible { get; set; } = true;
    public ICollection<RepositoryTechnology> Technologies { get; set; } = new List<RepositoryTechnology>();
    public ICollection<RepositoryRemote> Remotes { get; set; } = new List<RepositoryRemote>();
}

public enum RepositoryStatus
{
    Unknown,
    Clean,
    Dirty,
    Missing,
    Unavailable
}

public enum RepositoryKind
{
    Normal,
    Worktree
}

public sealed class RepositoryTechnology
{
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public required string Name { get; set; }
}
