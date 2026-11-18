namespace DeveloperControlCenter.Domain;

public enum WorkSessionStatus { Open, Closed, Abandoned }
public enum PendingItemStatus { Open, Blocked, Done, Deferred }
public enum PendingItemPriority { Low, Normal, High, Critical }
public enum WorkEvidenceKind { FileReference, Url, Commit, Note }

public sealed class WorkSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string ProjectNameSnapshot { get; set; }
    public required string Title { get; set; }
    public string CreationKey { get; set; } = "";
    public string CreationPayloadHash { get; set; } = "";
    public WorkSessionStatus Status { get; set; } = WorkSessionStatus.Open;
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAtUtc { get; set; }
    public ICollection<WorkSessionRepository> Repositories { get; set; } = new List<WorkSessionRepository>();
    public ICollection<Checkpoint> Checkpoints { get; set; } = new List<Checkpoint>();
}

public sealed class WorkSessionRepository
{
    public Guid WorkSessionId { get; set; }
    public WorkSession? WorkSession { get; set; }
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
}

public sealed class Checkpoint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkSessionId { get; set; }
    public WorkSession? WorkSession { get; set; }
    public int Sequence { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public ICollection<CheckpointRevision> Revisions { get; set; } = new List<CheckpointRevision>();
}

public sealed class CheckpointRevision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CheckpointId { get; set; }
    public Checkpoint? Checkpoint { get; set; }
    public int Revision { get; set; }
    public int FormatVersion { get; set; } = 1;
    public required string Title { get; set; }
    public required string Summary { get; set; }
    public required string ContentMarkdown { get; set; }
    public required string PayloadHash { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<WorkDecision> Decisions { get; set; } = new List<WorkDecision>();
    public ICollection<WorkPendingItem> PendingItems { get; set; } = new List<WorkPendingItem>();
    public ICollection<WorkEvidence> Evidence { get; set; } = new List<WorkEvidence>();
}

public sealed class WorkDecision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CheckpointRevisionId { get; set; }
    public CheckpointRevision? CheckpointRevision { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public string? Rationale { get; set; }
}

public sealed class WorkPendingItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CheckpointRevisionId { get; set; }
    public CheckpointRevision? CheckpointRevision { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public PendingItemStatus Status { get; set; } = PendingItemStatus.Open;
    public PendingItemPriority Priority { get; set; } = PendingItemPriority.Normal;
}

public sealed class WorkEvidence
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CheckpointRevisionId { get; set; }
    public CheckpointRevision? CheckpointRevision { get; set; }
    public WorkEvidenceKind Kind { get; set; }
    public required string Label { get; set; }
    public Guid? RepositoryId { get; set; }
    public string? RelativePath { get; set; }
    public string? Value { get; set; }
}
