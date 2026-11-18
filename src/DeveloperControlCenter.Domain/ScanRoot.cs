namespace DeveloperControlCenter.Domain;

public sealed class ScanRoot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Path { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MaxDepth { get; set; } = ScanLimits.DefaultDepth;
    public int MaxDirectories { get; set; } = ScanLimits.DefaultDirectories;
    public bool FollowLinks { get; set; }
    public bool IsAccessible { get; set; }
    public DateTimeOffset? LastScannedAtUtc { get; set; }
    public string? LastError { get; set; }
}
