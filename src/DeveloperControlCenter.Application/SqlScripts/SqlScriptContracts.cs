using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.SqlScripts;

public sealed record RegisterSqlScriptInput(Guid ProjectId, Guid? ProjectComponentId, Guid RepositoryId,
    string RelativePath, string ScriptKey, string Name, string IdempotencyKey);
public sealed record SqlScriptView(Guid Id, Guid ProjectId, Guid? ProjectComponentId, string ScriptKey, string Name,
    bool IsActive, Guid RepositoryId, string RepositoryPath, string RelativePath, SqlScriptSourceState SourceState,
    Guid? CurrentRevisionId, string? CurrentSha256, DateTimeOffset? LastScannedAtUtc, string? LastScanMessage);
public sealed record SqlScriptRevisionView(Guid Id, Guid SqlScriptId, string Sha256, long ByteLength, string EncodingName,
    string SourcePathSnapshot, DateTimeOffset RecordedAtUtc);
public sealed record SqlScriptScanView(SqlScriptView Script, bool RevisionAdded, string? Sha256);
public sealed record IncludeReleaseSqlScriptInput(Guid SqlScriptId, Guid RevisionId, Guid? ProjectComponentId, int Order, string IdempotencyKey);
public sealed record AddSqlScriptDependencyInput(Guid PrerequisiteReleaseSqlScriptId, string IdempotencyKey);
public sealed record ReleaseSqlScriptView(Guid Id, Guid ReleaseId, Guid SqlScriptId, Guid RevisionId, Guid? ProjectComponentId,
    string ScriptName, string RelativePath, string Sha256, int Order, IReadOnlyCollection<Guid> PrerequisiteIds);
public sealed record CreateSqlScriptExecutionInput(Guid ReleaseSqlScriptId, Guid EnvironmentId, string Actor,
    DateTimeOffset DeclaredAtUtc, string IdempotencyKey);
public sealed record AddSqlScriptExecutionEventInput(SqlScriptExecutionState State, string Actor, DateTimeOffset DeclaredAtUtc,
    string? Justification, string IdempotencyKey);
public sealed record AddSqlScriptEvidenceInput(SqlScriptEvidenceKind Kind, string Label, string? Value, Guid? RepositoryId,
    string? RelativePath, string AddedBy, DateTimeOffset DeclaredAtUtc, string IdempotencyKey);
public sealed record SqlScriptExecutionEventView(Guid Id, SqlScriptExecutionState State, string Actor, string? Justification,
    DateTimeOffset DeclaredAtUtc, DateTimeOffset CapturedAtUtc);
public sealed record SqlScriptEvidenceView(Guid Id, SqlScriptEvidenceKind Kind, string Label, string? Value, Guid? RepositoryId,
    string? RelativePath, string AddedBy, DateTimeOffset DeclaredAtUtc, DateTimeOffset CapturedAtUtc);
public sealed record SqlScriptExecutionView(Guid Id, Guid ReleaseSqlScriptId, Guid EnvironmentId, string EnvironmentName,
    string ScriptName, string Sha256, string Actor, int Sequence, DateTimeOffset CapturedAtUtc, SqlScriptExecutionState State,
    IReadOnlyCollection<SqlScriptExecutionEventView> Events, IReadOnlyCollection<SqlScriptEvidenceView> Evidence);
public sealed record SqlScriptEnvironmentRow(Guid ReleaseSqlScriptId, Guid SqlScriptId, Guid RevisionId, string ScriptName,
    string Sha256, int Order, Guid EnvironmentId, string EnvironmentName, SqlScriptExecutionState? LatestState,
    DateTimeOffset? LastDeclaredAtUtc, DateTimeOffset? LastCapturedAtUtc, bool IsPending, bool IsUncertain,
    bool DependenciesSatisfied, string? BlockingReason);

public interface ISqlScriptApplicationService
{
    Task<IReadOnlyCollection<SqlScriptView>> SearchAsync(Guid? projectId, Guid? componentId, Guid? repositoryId, string? text, CancellationToken ct);
    Task<SqlScriptView?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyCollection<SqlScriptRevisionView>> GetRevisionsAsync(Guid id, CancellationToken ct);
    Task<SqlScriptView> RegisterAsync(RegisterSqlScriptInput input, CancellationToken ct);
    Task<SqlScriptScanView> ScanAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyCollection<ReleaseSqlScriptView>> GetReleaseScriptsAsync(Guid releaseId, CancellationToken ct);
    Task<ReleaseSqlScriptView> IncludeInReleaseAsync(Guid releaseId, IncludeReleaseSqlScriptInput input, CancellationToken ct);
    Task<ReleaseSqlScriptView> AddDependencyAsync(Guid releaseId, Guid releaseSqlScriptId, AddSqlScriptDependencyInput input, CancellationToken ct);
    Task<SqlScriptExecutionView> CreateExecutionAsync(CreateSqlScriptExecutionInput input, CancellationToken ct);
    Task<SqlScriptExecutionEventView> AddExecutionEventAsync(Guid executionId, AddSqlScriptExecutionEventInput input, CancellationToken ct);
    Task<SqlScriptEvidenceView> AddEvidenceAsync(Guid executionId, AddSqlScriptEvidenceInput input, CancellationToken ct);
    Task<IReadOnlyCollection<SqlScriptExecutionView>> GetHistoryAsync(Guid? projectId, Guid? repositoryId, Guid? environmentId, CancellationToken ct);
    Task<IReadOnlyCollection<SqlScriptEnvironmentRow>> GetEnvironmentStatusAsync(Guid releaseId, Guid environmentId, CancellationToken ct);
}

public interface ISqlScriptSourceReader
{
    Task<SqlScriptSourceSnapshot> ReadAsync(Guid repositoryId, string relativePath, CancellationToken ct);
}

public sealed record SqlScriptSourceSnapshot(string Sha256, long ByteLength, string EncodingName);
public sealed class SqlScriptValidationException(string message) : Exception(message);
public sealed class SqlScriptConflictException(string message) : Exception(message);
public sealed class SqlScriptSourceReadException(SqlScriptSourceState state, string message) : Exception(message)
{
    public SqlScriptSourceState State { get; } = state;
}
