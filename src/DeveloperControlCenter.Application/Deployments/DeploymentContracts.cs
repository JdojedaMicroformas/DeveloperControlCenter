using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.Deployments;

public sealed record EnvironmentInput(Guid ProjectId, string Name, string Code, int SortOrder = 0);
public sealed record ComponentInput(Guid ProjectId, string Name, ProjectComponentKind Kind, string? Description);
public sealed record ReleaseInput(Guid ProjectId, string Name, string? Description, string IdempotencyKey);
public sealed record ReleaseComponentInput(Guid ProjectComponentId, string? SourceCommitSha, string? ArtifactVersion, string? ArtifactHashSha256, string? ArtifactIdentifier);
public sealed record ReleaseLinkInput(Guid JiraIssueId, long? GitHubItemId);
public sealed record DeploymentInput(Guid ReleaseComponentId, Guid EnvironmentId, DeploymentKind Kind, Guid? RollbackSourceDeploymentId,
    string? SourceCommitSha, string? ArtifactVersion, string? ArtifactHashSha256, string? ArtifactIdentifier,
    string ResponsiblePerson, string? Notes, string IdempotencyKey);
public sealed record DeploymentEventInput(DeploymentEventKind Kind, DeploymentDeclaredStatus? DeclaredStatus, string Actor, string? Message, string IdempotencyKey);
public sealed record DeploymentEvidenceInput(DeploymentEvidenceKind Kind, string Label, string? Value, Guid? RepositoryId, string? RelativePath, string AddedBy, string IdempotencyKey);
public sealed record DeploymentVerificationInput(DeploymentVerificationKind Kind, DeploymentVerificationOutcome Outcome, string VerifiedBy,
    string? ObservedArtifactVersion, string? ObservedArtifactHashSha256, string? ObservedArtifactIdentifier,
    string? Notes, IReadOnlyCollection<Guid> EvidenceIds, string IdempotencyKey);

public sealed record DeploymentEnvironmentView(Guid Id, Guid ProjectId, string Name, string Code, int SortOrder, bool IsActive);
public sealed record DeploymentComponentView(Guid Id, Guid ProjectId, string Name, ProjectComponentKind Kind, string? Description, bool IsActive, IReadOnlyCollection<Guid> RepositoryIds);
public sealed record ReleaseView(Guid Id, Guid ProjectId, string Name, string? Description, ReleaseStatus Status, DateTimeOffset CreatedAtUtc, DateTimeOffset? ClosedAtUtc,
    IReadOnlyCollection<ReleaseComponentView> Components, IReadOnlyCollection<ReleaseEventView> Events);
public sealed record ReleaseEventView(Guid Id, ReleaseStatus? PreviousStatus, ReleaseStatus NewStatus, string Actor, DateTimeOffset OccurredAtUtc);
public sealed record ReleaseComponentView(Guid Id, Guid ProjectComponentId, string ComponentName, ProjectComponentKind ComponentKind,
    string? SourceCommitSha, string? ArtifactVersion, string? ArtifactHashSha256, string? ArtifactIdentifier,
    IReadOnlyCollection<string> JiraKeys, IReadOnlyCollection<string> GitHubKeys);
public sealed record DeploymentLinkOptions(IReadOnlyCollection<DeploymentJiraOption> JiraIssues, IReadOnlyCollection<DeploymentGitHubOption> GitHubItems);
public sealed record DeploymentJiraOption(Guid Id, string Key, string Summary);
public sealed record DeploymentGitHubOption(long Id, string Key, GitHubItemKind Kind, string? Title);
public sealed record DeploymentAttemptView(Guid Id, Guid ReleaseComponentId, Guid EnvironmentId, string ReleaseName, string ComponentName,
    string EnvironmentName, DeploymentKind Kind, Guid? RollbackSourceDeploymentId, string? SourceCommitSha, string? ArtifactVersion,
    string? ArtifactHashSha256, string? ArtifactIdentifier, string ResponsiblePerson, DeploymentDeclaredStatus DeclaredStatus,
    DateTimeOffset CreatedAtUtc, IReadOnlyCollection<DeploymentEventView> Events, IReadOnlyCollection<DeploymentEvidenceView> Evidence,
    IReadOnlyCollection<DeploymentVerificationView> Verifications);
public sealed record DeploymentEventView(Guid Id, DeploymentEventKind Kind, DeploymentDeclaredStatus? DeclaredStatus, string Actor, string? Message, DateTimeOffset OccurredAtUtc);
public sealed record DeploymentEvidenceView(Guid Id, DeploymentEvidenceKind Kind, string Label, string? Value, Guid? RepositoryId, string? RelativePath, string AddedBy, DateTimeOffset AddedAtUtc);
public sealed record DeploymentVerificationView(Guid Id, DeploymentVerificationKind Kind, DeploymentVerificationOutcome Outcome, string VerifiedBy,
    string? ObservedArtifactVersion, string? ObservedArtifactHashSha256, string? ObservedArtifactIdentifier, string? Notes,
    DateTimeOffset VerifiedAtUtc, IReadOnlyCollection<Guid> EvidenceIds, bool HasSufficientEvidence);
public sealed record DeploymentMatrixRow(Guid ReleaseComponentId, string ComponentName, string? DesiredVersion, string? DesiredHash,
    Guid EnvironmentId, string EnvironmentName, Guid? LatestAttemptId, DeploymentDeclaredStatus? LatestAttemptStatus,
    string? LatestAttemptVersion, string? LatestAttemptHash, Guid? LastSuccessfulDeclaredAttemptId,
    string? LastSuccessfulDeclaredVersion, string? LastSuccessfulDeclaredHash, string? LastVerifiedVersion, string? LastVerifiedHash, DateTimeOffset? LastVerifiedAtUtc,
    DeploymentConfidence Confidence, bool IsDeploymentPending, bool IsVerificationPending, bool IsUncertain, string? UncertaintyReason);
public sealed record EnvironmentComparison(Guid ProjectId, Guid LeftEnvironmentId, string LeftEnvironment, Guid RightEnvironmentId,
    string RightEnvironment, IReadOnlyCollection<EnvironmentComparisonRow> Components);
public sealed record EnvironmentComparisonRow(Guid ProjectComponentId, string ComponentName, string? LeftVersion, string? LeftHash,
    DeploymentConfidence LeftConfidence, string? RightVersion, string? RightHash, DeploymentConfidence RightConfidence, string Comparison);

public interface IDeploymentService
{
    Task<IReadOnlyCollection<DeploymentEnvironmentView>> GetEnvironmentsAsync(Guid projectId, CancellationToken ct);
    Task<DeploymentEnvironmentView> SaveEnvironmentAsync(EnvironmentInput input, CancellationToken ct);
    Task SetEnvironmentActiveAsync(Guid id, bool active, CancellationToken ct);
    Task<IReadOnlyCollection<DeploymentComponentView>> GetComponentsAsync(Guid projectId, CancellationToken ct);
    Task<DeploymentComponentView> SaveComponentAsync(ComponentInput input, CancellationToken ct);
    Task<DeploymentComponentView> UpdateComponentAsync(Guid id, ComponentInput input, CancellationToken ct);
    Task SetComponentActiveAsync(Guid id, bool active, CancellationToken ct);
    Task LinkRepositoryAsync(Guid componentId, Guid repositoryId, bool remove, CancellationToken ct);
    Task<IReadOnlyCollection<ReleaseView>> GetReleasesAsync(Guid projectId, CancellationToken ct);
    Task<ReleaseView> CreateReleaseAsync(ReleaseInput input, CancellationToken ct);
    Task<ReleaseComponentView> AddReleaseComponentAsync(Guid releaseId, ReleaseComponentInput input, CancellationToken ct);
    Task LinkReleaseComponentAsync(Guid releaseComponentId, ReleaseLinkInput input, CancellationToken ct);
    Task<DeploymentLinkOptions> GetLinkOptionsAsync(Guid projectId, CancellationToken ct);
    Task SetReleaseStatusAsync(Guid releaseId, ReleaseStatus status, string actor, string idempotencyKey, CancellationToken ct);
    Task<DeploymentAttemptView> CreateDeploymentAsync(DeploymentInput input, CancellationToken ct);
    Task<DeploymentEventView> AddEventAsync(Guid deploymentId, DeploymentEventInput input, CancellationToken ct);
    Task<DeploymentEvidenceView> AddEvidenceAsync(Guid deploymentId, DeploymentEvidenceInput input, CancellationToken ct);
    Task<DeploymentVerificationView> AddVerificationAsync(Guid deploymentId, DeploymentVerificationInput input, CancellationToken ct);
    Task<IReadOnlyCollection<DeploymentAttemptView>> GetHistoryAsync(Guid releaseId, CancellationToken ct);
    Task<IReadOnlyCollection<DeploymentMatrixRow>> GetMatrixAsync(Guid releaseId, IReadOnlyCollection<Guid>? environmentIds, CancellationToken ct);
    Task<EnvironmentComparison> CompareAsync(Guid leftEnvironmentId, Guid rightEnvironmentId, CancellationToken ct);
}

public sealed class DeploymentConflictException(string message) : Exception(message);
public sealed class DeploymentValidationException(string message) : Exception(message);
