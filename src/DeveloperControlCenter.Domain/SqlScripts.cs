namespace DeveloperControlCenter.Domain;

public enum SqlScriptSourceState { Current, Modified, Missing, Unavailable }
public enum SqlScriptExecutionState { Planned, Started, Succeeded, Failed, Cancelled, Skipped, NotApplicable }
public enum SqlScriptEvidenceKind { Text, RelativeFileReference, ExternalReference }

public sealed class SqlScript
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public Guid? ProjectComponentId { get; set; }
    public ProjectComponent? ProjectComponent { get; set; }
    public required string ScriptKey { get; set; }
    public required string Name { get; set; }
    public required string CreationIdempotencyKey { get; set; }
    public required string CreationPayloadHash { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<SqlScriptRevision> Revisions { get; set; } = new List<SqlScriptRevision>();
    public ICollection<SqlScriptRepository> Repositories { get; set; } = new List<SqlScriptRepository>();
}

public sealed class SqlScriptRevision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SqlScriptId { get; set; }
    public SqlScript? SqlScript { get; set; }
    public required string Sha256 { get; set; }
    public long ByteLength { get; set; }
    public required string EncodingName { get; set; }
    public required string SourcePathSnapshot { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SqlScriptRepository
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SqlScriptId { get; set; }
    public SqlScript? SqlScript { get; set; }
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public required string RelativePath { get; set; }
    public Guid? CurrentRevisionId { get; set; }
    public SqlScriptRevision? CurrentRevision { get; set; }
    public SqlScriptSourceState SourceState { get; set; } = SqlScriptSourceState.Current;
    public DateTimeOffset? LastScannedAtUtc { get; set; }
    public string? LastScanMessage { get; set; }
}

public sealed class ReleaseSqlScript
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseId { get; set; }
    public Release? Release { get; set; }
    public Guid SqlScriptId { get; set; }
    public SqlScript? SqlScript { get; set; }
    public Guid SqlScriptRevisionId { get; set; }
    public SqlScriptRevision? SqlScriptRevision { get; set; }
    public Guid? ProjectComponentId { get; set; }
    public ProjectComponent? ProjectComponent { get; set; }
    public required string ScriptNameSnapshot { get; set; }
    public required string SourcePathSnapshot { get; set; }
    public required string Sha256Snapshot { get; set; }
    public int Order { get; set; }
    public required string CreationIdempotencyKey { get; set; }
    public required string CreationPayloadHash { get; set; }
    public ICollection<ReleaseSqlScriptDependency> Prerequisites { get; set; } = new List<ReleaseSqlScriptDependency>();
}

public sealed class ReleaseSqlScriptDependency
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseSqlScriptId { get; set; }
    public ReleaseSqlScript? ReleaseSqlScript { get; set; }
    public Guid PrerequisiteReleaseSqlScriptId { get; set; }
    public ReleaseSqlScript? PrerequisiteReleaseSqlScript { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SqlScriptExecution
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseSqlScriptId { get; set; }
    public ReleaseSqlScript? ReleaseSqlScript { get; set; }
    public Guid EnvironmentId { get; set; }
    public EnvironmentConfiguration? Environment { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public required string Actor { get; set; }
    public int Sequence { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<SqlScriptExecutionEvent> Events { get; set; } = new List<SqlScriptExecutionEvent>();
    public ICollection<SqlScriptExecutionEvidence> Evidence { get; set; } = new List<SqlScriptExecutionEvidence>();
}

public sealed class SqlScriptExecutionEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SqlScriptExecutionId { get; set; }
    public SqlScriptExecution? SqlScriptExecution { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public SqlScriptExecutionState State { get; set; }
    public required string Actor { get; set; }
    public string? Justification { get; set; }
    public int Sequence { get; set; }
    public DateTimeOffset DeclaredAtUtc { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SqlScriptExecutionEvidence
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SqlScriptExecutionId { get; set; }
    public SqlScriptExecution? SqlScriptExecution { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public SqlScriptEvidenceKind Kind { get; set; }
    public required string Label { get; set; }
    public string? Value { get; set; }
    public Guid? RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public string? RelativePath { get; set; }
    public required string AddedBy { get; set; }
    public DateTimeOffset DeclaredAtUtc { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
