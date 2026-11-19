namespace DeveloperControlCenter.Domain;

public enum ProjectComponentKind { Backend, Frontend, Worker, Api, Sql, Other }
public enum ReleaseStatus { Draft, Active, Closed, Cancelled }
public enum DeploymentKind { Standard, Rollback }
public enum DeploymentDeclaredStatus { Planned, Started, Succeeded, Failed, Cancelled }
public enum DeploymentVerificationKind { Manual, AuthenticatedAutomation, DeclaredAutomationEvidence }
public enum DeploymentVerificationOutcome { Approved, Failed, Inconclusive, NotVerified }
public enum DeploymentConfidence { None, Declared, EvidenceReported, ManuallyVerified, AuthenticatedAutomationVerified, Uncertain }
public enum DeploymentEventKind { StatusChanged, NoteAdded, RollbackRecorded }
public enum DeploymentEvidenceKind { Text, RelativeFileReference, ArtifactReference, ExternalReadOnlyReference }

public sealed class EnvironmentConfiguration
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string Name { get; set; }
    public required string Code { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ProjectComponent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string Name { get; set; }
    public ProjectComponentKind Kind { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<ProjectComponentRepository> Repositories { get; set; } = new List<ProjectComponentRepository>();
}

public sealed class ProjectComponentRepository
{
    public Guid ComponentId { get; set; }
    public ProjectComponent? Component { get; set; }
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Release
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public ReleaseStatus Status { get; set; } = ReleaseStatus.Draft;
    public required string CreationIdempotencyKey { get; set; }
    public required string CreationPayloadHash { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public ICollection<ReleaseComponent> Components { get; set; } = new List<ReleaseComponent>();
    public ICollection<ReleaseEvent> Events { get; set; } = new List<ReleaseEvent>();
}

public sealed class ReleaseEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseId { get; set; }
    public Release? Release { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public ReleaseStatus? PreviousStatus { get; set; }
    public ReleaseStatus NewStatus { get; set; }
    public required string Actor { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ReleaseComponent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseId { get; set; }
    public Release? Release { get; set; }
    public Guid ProjectComponentId { get; set; }
    public ProjectComponent? ProjectComponent { get; set; }
    public required string ComponentNameSnapshot { get; set; }
    public ProjectComponentKind ComponentKindSnapshot { get; set; }
    public string? SourceCommitSha { get; set; }
    public string? ArtifactVersion { get; set; }
    public string? ArtifactHashSha256 { get; set; }
    public string? ArtifactIdentifier { get; set; }
    public ICollection<ReleaseComponentJiraIssue> JiraIssues { get; set; } = new List<ReleaseComponentJiraIssue>();
    public ICollection<ReleaseComponentGitHubItem> GitHubItems { get; set; } = new List<ReleaseComponentGitHubItem>();
}

public sealed class ReleaseComponentJiraIssue
{
    public Guid ReleaseComponentId { get; set; }
    public ReleaseComponent? ReleaseComponent { get; set; }
    public Guid JiraIssueId { get; set; }
    public JiraIssue? JiraIssue { get; set; }
    public string? IssueKeySnapshot { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ReleaseComponentGitHubItem
{
    public Guid ReleaseComponentId { get; set; }
    public ReleaseComponent? ReleaseComponent { get; set; }
    public long GitHubItemId { get; set; }
    public GitHubItem? GitHubItem { get; set; }
    public required string ExternalKeySnapshot { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class DeploymentAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseComponentId { get; set; }
    public ReleaseComponent? ReleaseComponent { get; set; }
    public Guid EnvironmentId { get; set; }
    public EnvironmentConfiguration? Environment { get; set; }
    public required string ReleaseNameSnapshot { get; set; }
    public required string ComponentNameSnapshot { get; set; }
    public required string EnvironmentNameSnapshot { get; set; }
    public DeploymentKind Kind { get; set; } = DeploymentKind.Standard;
    public Guid? RollbackSourceDeploymentId { get; set; }
    public DeploymentAttempt? RollbackSourceDeployment { get; set; }
    public string? SourceCommitSha { get; set; }
    public string? ArtifactVersion { get; set; }
    public string? ArtifactHashSha256 { get; set; }
    public string? ArtifactIdentifier { get; set; }
    public required string CreationIdempotencyKey { get; set; }
    public required string CreationPayloadHash { get; set; }
    public required string ResponsiblePerson { get; set; }
    public DeploymentDeclaredStatus DeclaredStatus { get; set; } = DeploymentDeclaredStatus.Planned;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public string? Notes { get; set; }
    public ICollection<DeploymentEvent> Events { get; set; } = new List<DeploymentEvent>();
    public ICollection<DeploymentEvidence> Evidence { get; set; } = new List<DeploymentEvidence>();
    public ICollection<DeploymentVerification> Verifications { get; set; } = new List<DeploymentVerification>();
}

public sealed class DeploymentEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeploymentId { get; set; }
    public DeploymentAttempt? Deployment { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DeploymentEventKind Kind { get; set; }
    public DeploymentDeclaredStatus? DeclaredStatus { get; set; }
    public required string Actor { get; set; }
    public string? Message { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class DeploymentEvidence
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeploymentId { get; set; }
    public DeploymentAttempt? Deployment { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DeploymentEvidenceKind Kind { get; set; }
    public required string Label { get; set; }
    public string? Value { get; set; }
    public Guid? RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public string? RelativePath { get; set; }
    public required string AddedBy { get; set; }
    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class DeploymentVerification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeploymentId { get; set; }
    public DeploymentAttempt? Deployment { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DeploymentVerificationKind Kind { get; set; }
    public DeploymentVerificationOutcome Outcome { get; set; }
    public required string VerifiedBy { get; set; }
    public string? ObservedArtifactVersion { get; set; }
    public string? ObservedArtifactHashSha256 { get; set; }
    public string? ObservedArtifactIdentifier { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset VerifiedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<DeploymentVerificationEvidence> Evidence { get; set; } = new List<DeploymentVerificationEvidence>();
}

public sealed class DeploymentVerificationEvidence
{
    public Guid VerificationId { get; set; }
    public DeploymentVerification? Verification { get; set; }
    public Guid EvidenceId { get; set; }
    public DeploymentEvidence? Evidence { get; set; }
}
