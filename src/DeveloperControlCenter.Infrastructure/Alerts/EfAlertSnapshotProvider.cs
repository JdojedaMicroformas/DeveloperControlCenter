using System.Text.Json;
using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Application.WorkMemory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.Alerts;

public sealed class EfAlertSnapshotProvider(IDbContextFactory<ControlCenterDbContext> databaseFactory, TimeProvider timeProvider)
{
    private static readonly string[] DefaultTerminalStatuses = ["done", "closed", "resolved"];
    private static readonly TimeSpan MaximumCacheAge = TimeSpan.FromHours(24);

    public async Task<AlertEvaluationSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var now = timeProvider.GetUtcNow();
        var projectRows = await db.Projects.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        var projects = projectRows.Select(x => new ProjectDashboardSnapshot(x.Id, x.Name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            Array.Empty<AlertSourceCoverageView>())).ToList();
        var projectMap = projects.ToDictionary(x => x.ProjectId, x => new MutableProjectSnapshot(x));
        var observations = new List<AlertConditionObservation>();
        var coverage = new List<AlertSourceCoverageView>();

        var jiraInstances = await db.JiraInstances.AsNoTracking().Include(x => x.Projects).ToListAsync(ct);
        var jiraIssues = await db.JiraIssues.AsNoTracking().Include(x => x.JiraInstance).Include(x => x.JiraProject)
            .ThenInclude(x => x!.LocalProjectLinks).Include(x => x.ProjectLinks).Include(x => x.RepositoryLinks)
            .ThenInclude(x => x.Repository).ToListAsync(ct);
        foreach (var instance in jiraInstances)
        {
            var associatedProjects = instance.Projects.SelectMany(x => x.LocalProjectLinks).Select(x => x.ProjectId).Distinct().ToArray();
            var state = ConnectorState(instance.State.ToString(), instance.LastSuccessfulSyncAtUtc);
            observations.Add(Observation("connector-stale", null, AlertSourceKind.Connector, $"jira:{instance.Id:N}", "jira",
                $"Jira · {CleanLabel(instance.Name)}", "El estado del conector Jira requiere atención.",
                true, true, state, instance.LastSuccessfulSyncAtUtc ?? instance.LastTestedAtUtc, [], now));
            coverage.Add(Coverage($"jira:{instance.Id:N}", state, instance.LastSuccessfulSyncAtUtc, instance.LastSuccessfulSyncAtUtc ?? instance.LastTestedAtUtc, instance.LastError));
            foreach (var projectId in associatedProjects)
                if (projectMap.TryGetValue(projectId, out var project)) project.Coverage.Add(Coverage($"jira:{instance.Id:N}", state, instance.LastSuccessfulSyncAtUtc, instance.LastSuccessfulSyncAtUtc ?? instance.LastTestedAtUtc, instance.LastError));
        }
        foreach (var issue in jiraIssues)
        {
            var projectIds = issue.JiraProject?.LocalProjectLinks.Select(x => x.ProjectId)
                .Concat(issue.ProjectLinks.Select(x => x.ProjectId))
                .Concat(issue.RepositoryLinks.Where(x => x.Repository?.ProjectId.HasValue == true).Select(x => x.Repository!.ProjectId.GetValueOrDefault()))
                .Distinct().ToArray() ?? [];
            foreach (var projectId in projectIds)
            {
                if (!projectMap.TryGetValue(projectId, out var project)) continue;
                var updatedAt = issue.JiraUpdatedAtUtc ?? issue.LastObservedAtUtc ?? issue.SyncedAtUtc;
                var instance = issue.JiraInstance;
                var fresh = !issue.IsStale && instance?.State == JiraConnectionState.Connected &&
                    instance.LastSuccessfulSyncAtUtc is { } jiraSync && now - jiraSync < MaximumCacheAge;
                var status = issue.StatusName;
                var isTerminal = status is not null && DefaultTerminalStatuses.Contains(status, StringComparer.OrdinalIgnoreCase);
                observations.Add(Observation("jira-inactive", projectId, AlertSourceKind.JiraIssue,
                    $"{issue.JiraInstanceId:N}:{issue.ExternalIssueId}", "issue", $"{issue.IssueKey}: {CleanLabel(issue.Summary)}",
                    $"Jira {issue.IssueKey} no ha tenido actividad reciente.", true, fresh, status, updatedAt,
                    DefaultTerminalStatuses, issue.LastObservedAtUtc ?? issue.SyncedAtUtc));
                if (!isTerminal && fresh) project.OpenJiraIssues++;
                if (!isTerminal && fresh && now - updatedAt >= TimeSpan.FromDays(5)) project.StalledJiraIssues++;
            }
        }

        var githubRepositories = await db.GitHubRepositories.AsNoTracking().Include(x => x.Installation).Include(x => x.LocalLinks).ToListAsync(ct);
        var componentRepositoryLinks = await db.ProjectComponentRepositories.AsNoTracking().Select(x => new ProjectRepositoryLink(x.RepositoryId, x.Component!.ProjectId)).ToListAsync(ct);
        var githubById = githubRepositories.ToDictionary(x => x.GitHubId);
        foreach (var installation in await db.GitHubInstallations.AsNoTracking().ToListAsync(ct))
        {
            var state = ConnectorState(installation.State.ToString(), installation.LastSuccessfulSyncAtUtc);
            observations.Add(Observation("connector-stale", null, AlertSourceKind.Connector, $"github:{installation.Id:N}", "github",
                $"GitHub · {CleanLabel(installation.Name)}", "El estado del conector GitHub requiere atención.",
                true, true, state, installation.LastSuccessfulSyncAtUtc ?? installation.LastTestedAtUtc, [], now));
            coverage.Add(Coverage($"github:{installation.Id:N}", state, installation.LastSuccessfulSyncAtUtc, installation.LastSuccessfulSyncAtUtc ?? installation.LastTestedAtUtc, installation.LastError));
            foreach (var projectId in githubRepositories.Where(x => x.InstallationId == installation.Id).SelectMany(repository => LinkedProjectIds(repository, componentRepositoryLinks)).Distinct())
                if (projectMap.TryGetValue(projectId, out var project)) project.Coverage.Add(Coverage($"github:{installation.Id:N}", state, installation.LastSuccessfulSyncAtUtc, installation.LastSuccessfulSyncAtUtc ?? installation.LastTestedAtUtc, installation.LastError));
        }
        var githubItems = await db.GitHubItems.AsNoTracking().Include(x => x.GitHubRepository).ThenInclude(x => x!.Installation)
            .Include(x => x.GitHubRepository).ThenInclude(x => x!.LocalLinks).ThenInclude(x => x.Repository).ToListAsync(ct);
        foreach (var item in githubItems.Where(x => x.Kind == GitHubItemKind.PullRequest))
        {
            if (item.GitHubRepository is null) continue;
            var installed = item.GitHubRepository.Installation;
            var monitoredAndAvailable = item.GitHubRepository.IsMonitored && item.GitHubRepository.IsAvailableInInstallation;
            var fresh = monitoredAndAvailable && !item.IsStale && installed?.State == GitHubConnectionState.Connected &&
                    item.GitHubRepository.LastSuccessfulSyncAtUtc is { } sync && now - sync < MaximumCacheAge;
            foreach (var projectId in LinkedProjectIds(item.GitHubRepository, componentRepositoryLinks))
            {
                observations.Add(Observation("pr-inactive", projectId, AlertSourceKind.GitHubPullRequest,
                    $"{item.GitHubRepositoryId}:{item.ExternalKey}", "pull-request", $"PR {item.ExternalKey}: {CleanLabel(item.Title)}",
                    "El pull request permanece abierto sin actividad reciente.", monitoredAndAvailable, fresh, item.State,
                    item.RemoteUpdatedAtUtc, [], item.SyncedAtUtc));
                if (projectMap.TryGetValue(projectId, out var project) && fresh && item.State?.Equals("open", StringComparison.OrdinalIgnoreCase) == true)
                    project.OpenPullRequests++;
            }
        }
        foreach (var group in githubItems.Where(x => x.Kind is GitHubItemKind.CheckRun or GitHubItemKind.CommitStatus)
                     .GroupBy(x => new { x.GitHubRepositoryId, x.Sha, Check = x.Title ?? x.ExternalKey }))
        {
            var latest = group.OrderByDescending(x => x.RemoteUpdatedAtUtc ?? x.SyncedAtUtc).ThenByDescending(x => x.SyncedAtUtc).First();
            if (latest.GitHubRepository is null || string.IsNullOrWhiteSpace(latest.Sha)) continue;
            var installation = latest.GitHubRepository.Installation;
            var monitoredAndAvailable = latest.GitHubRepository.IsMonitored && latest.GitHubRepository.IsAvailableInInstallation;
            var fresh = monitoredAndAvailable && !latest.IsStale && installation?.State == GitHubConnectionState.Connected &&
                    latest.GitHubRepository.LastSuccessfulSyncAtUtc is { } sync && now - sync < MaximumCacheAge;
            foreach (var projectId in LinkedProjectIds(latest.GitHubRepository, componentRepositoryLinks))
            {
                observations.Add(Observation("ci-failed", projectId, AlertSourceKind.GitHubCheck,
                    $"{latest.GitHubRepositoryId}:{latest.Sha}:{group.Key.Check}", $"sha:{latest.Sha}",
                    $"CI · {CleanLabel(group.Key.Check)}", "El resultado de CI más reciente conocido está fallido.", monitoredAndAvailable, fresh,
                    NormalizeCiState(latest.State), latest.RemoteUpdatedAtUtc ?? latest.SyncedAtUtc, [], latest.SyncedAtUtc));
                if (projectMap.TryGetValue(projectId, out var project) && fresh && NormalizeCiState(latest.State) == "failed") project.FailedCiChecks++;
            }
        }

        var sessions = await db.WorkSessions.AsNoTracking().Include(x => x.Checkpoints).ThenInclude(x => x.Revisions).ToListAsync(ct);
        foreach (var session in sessions.Where(x => x.ProjectId.HasValue))
        {
            var latestCheckpoint = session.Checkpoints.SelectMany(x => x.Revisions).OrderByDescending(x => x.CreatedAtUtc).FirstOrDefault();
            if (latestCheckpoint is null) continue;
            var relevantAt = latestCheckpoint.CreatedAtUtc;
            observations.Add(Observation("checkpoint-stale", session.ProjectId, AlertSourceKind.WorkSession,
                session.Id.ToString("N"), "checkpoint", $"{CleanLabel(session.Title)} · checkpoint {latestCheckpoint.Title}",
                "La sesión Codex abierta tiene un checkpoint antiguo.", true, true, session.Status == WorkSessionStatus.Open ? "open" : "closed",
                relevantAt, [], session.UpdatedAtUtc));
            if (session.ProjectId is Guid sessionProjectId && projectMap.TryGetValue(sessionProjectId, out var project))
            {
                if (session.Status == WorkSessionStatus.Open) project.OpenWorkSessions++;
                if (now - relevantAt <= TimeSpan.FromDays(7)) project.RecentCheckpoints++;
            }
        }

        var policies = await db.ReleaseRolloutPolicies.AsNoTracking().Include(x => x.Release).ThenInclude(x => x!.Components)
            .Include(x => x.Environment).Include(x => x.CompareAgainstEnvironment).Include(x => x.RequiredComponents)
            .ThenInclude(x => x.ReleaseComponent).ToListAsync(ct);
        var attempts = await db.DeploymentAttempts.AsNoTracking().Include(x => x.ReleaseComponent).ThenInclude(x => x!.Release)
            .Include(x => x.Environment).Include(x => x.Events).Include(x => x.Verifications).ThenInclude(x => x.Evidence)
            .ToListAsync(ct);
        var latestAttempts = attempts.GroupBy(x => (x.ReleaseComponentId, x.EnvironmentId))
            .ToDictionary(x => x.Key, x => x.OrderByDescending(a => a.CreatedAtUtc).ThenByDescending(a => a.Id).First());
        foreach (var releaseGroup in attempts.GroupBy(x => x.ReleaseComponent?.ReleaseId))
        {
            var projectId = releaseGroup.FirstOrDefault()?.ReleaseComponent?.Release?.ProjectId;
            if (projectId.HasValue && projectMap.TryGetValue(projectId.Value, out var project))
            {
                project.FailedDeployments += releaseGroup.Count(x => x.DeclaredStatus == DeploymentDeclaredStatus.Failed &&
                    latestAttempts.GetValueOrDefault((x.ReleaseComponentId, x.EnvironmentId))?.Id == x.Id);
                project.PendingDeployments += releaseGroup.Count(x => x.DeclaredStatus is DeploymentDeclaredStatus.Planned or DeploymentDeclaredStatus.Started &&
                    latestAttempts.GetValueOrDefault((x.ReleaseComponentId, x.EnvironmentId))?.Id == x.Id);
            }
        }
        foreach (var attempt in latestAttempts.Values)
        {
            var release = attempt.ReleaseComponent?.Release;
            if (release is null) continue;
            var projectId = release.ProjectId;
            var componentName = attempt.ComponentNameSnapshot;
            var scope = $"{attempt.ReleaseComponentId:N}:{attempt.EnvironmentId:N}";
            var state = attempt.DeclaredStatus.ToString().ToLowerInvariant();
            observations.Add(Observation("deployment-failed", projectId, AlertSourceKind.Deployment, attempt.Id.ToString("N"), scope,
                $"Despliegue fallido · {CleanLabel(componentName)} · {CleanLabel(attempt.EnvironmentNameSnapshot)}",
                "El último intento de despliegue está declarado como fallido.", true, true, state,
                attempt.Events.OrderByDescending(x => x.OccurredAtUtc).Select(x => (DateTimeOffset?)x.OccurredAtUtc).FirstOrDefault() ?? attempt.CreatedAtUtc, [], now));
            if (attempt.DeclaredStatus == DeploymentDeclaredStatus.Succeeded)
            {
                var isVerified = attempt.Verifications.Any(v => v.Outcome == DeploymentVerificationOutcome.Approved &&
                    v.Evidence.Count > 0 && ArtifactMatches(attempt, v));
                observations.Add(Observation("deployment-unverified", projectId, AlertSourceKind.Deployment, attempt.Id.ToString("N"), scope,
                    $"Despliegue sin verificación · {CleanLabel(componentName)} · {CleanLabel(attempt.EnvironmentNameSnapshot)}",
                    "El despliegue declarado exitoso aún no cuenta con verificación suficiente.", true, true,
                    isVerified ? "verified" : "unverified", attempt.EndedAtUtc ?? attempt.CreatedAtUtc, [], now));
            }
        }
        foreach (var policy in policies.Where(x => x.IsActive && x.Release is not null))
        {
            var release = policy.Release!;
            var required = policy.RequiredComponents.Select(x => x.ReleaseComponent).Where(x => x is not null).Cast<ReleaseComponent>().ToArray();
            if (required.Length == 0) continue;
            var completed = required.All(component => latestAttempts.TryGetValue((component.Id, policy.EnvironmentId), out var attempt) && attempt.DeclaredStatus == DeploymentDeclaredStatus.Succeeded);
            observations.Add(Observation("release-partial", release.ProjectId, AlertSourceKind.Release, release.Id.ToString("N"),
                $"environment:{policy.EnvironmentId:N}", $"Release parcial · {CleanLabel(release.Name)} · {CleanLabel(policy.Environment?.Name)}",
                "El rollout explícito aún tiene componentes requeridos pendientes.", true, true, completed ? "complete" : "pending",
                policy.TargetAtUtc, [], policy.UpdatedAtUtc, policy.GracePeriodMinutes));

            foreach (var component in required)
            {
                var includedScripts = await db.ReleaseSqlScripts.AsNoTracking().Where(x => x.ReleaseId == release.Id &&
                        (x.ProjectComponentId == component.ProjectComponentId))
                    .Select(x => new { x.Id, x.SqlScriptId, x.SqlScriptRevisionId, x.ScriptNameSnapshot, x.Sha256Snapshot })
                    .ToListAsync(ct);
                foreach (var script in includedScripts)
                {
                    var executions = await db.SqlScriptExecutions.AsNoTracking().Where(x => x.ReleaseSqlScriptId == script.Id && x.EnvironmentId == policy.EnvironmentId)
                        .Include(x => x.Events).ToListAsync(ct);
                    var latest = executions.OrderByDescending(x => x.Sequence).FirstOrDefault();
                    var scriptState = latest?.Events.OrderByDescending(x => x.Sequence).Select(x => x.State.ToString().ToLowerInvariant()).FirstOrDefault() ?? "pending";
                    var relevantAt = latest?.Events.OrderByDescending(x => x.Sequence).Select(x => (DateTimeOffset?)x.DeclaredAtUtc).FirstOrDefault() ?? policy.TargetAtUtc;
                    var key = $"{script.SqlScriptId:N}:{script.SqlScriptRevisionId:N}";
                    var isSkipped = scriptState == "skipped";
                    observations.Add(Observation("sql-pending", release.ProjectId, AlertSourceKind.SqlScript, key,
                        $"{policy.EnvironmentId:N}:{script.Id:N}", $"SQL pendiente · {CleanLabel(script.ScriptNameSnapshot)} · {CleanLabel(policy.Environment?.Name)}",
                        "La revisión de SQL incluida no tiene éxito declarado en el ambiente objetivo.", !isSkipped, true, scriptState,
                        relevantAt, [], latest?.CapturedAtUtc ?? policy.UpdatedAtUtc, policy.GracePeriodMinutes));
                    observations.Add(Observation("sql-failed", release.ProjectId, AlertSourceKind.SqlScript, key,
                        $"{policy.EnvironmentId:N}:{script.Id:N}", $"SQL fallido · {CleanLabel(script.ScriptNameSnapshot)} · {CleanLabel(policy.Environment?.Name)}",
                        "La revisión exacta del script SQL está declarada como fallida.", !isSkipped, true, scriptState,
                        relevantAt, [], latest?.CapturedAtUtc ?? policy.UpdatedAtUtc));
                    if (projectMap.TryGetValue(release.ProjectId, out var project))
                    {
                        if (!isSkipped && scriptState is not ("succeeded" or "notapplicable")) project.PendingSqlScripts++;
                        if (scriptState == "failed") project.FailedSqlScripts++;
                    }
                }
            }
            if (policy.RequireArtifactEquality && policy.CompareAgainstEnvironmentId.HasValue)
                AddEnvironmentEqualityObservations(policy, required, latestAttempts, observations, now);
            if (projectMap.TryGetValue(release.ProjectId, out var releaseProject) && release.Status is ReleaseStatus.Active or ReleaseStatus.Draft)
                releaseProject.ActiveReleases++;
        }

        var sqlEventTimes = await db.SqlScriptExecutionEvents.AsNoTracking().Select(x => (DateTimeOffset?)x.CapturedAtUtc).ToListAsync(ct);
        var cursorValues = new List<AlertEvaluationCursorValue>
        {
            new("jira", "all", Max(jiraIssues.Select(x => x.LastObservedAtUtc ?? x.SyncedAtUtc))),
            new("github", "all", Max(githubItems.Select(x => x.SyncedAtUtc))),
            new("work", "all", Max(sessions.Select(x => x.UpdatedAtUtc))),
            new("deployments", "all", Max(attempts.Select(x => x.Events.Select(e => e.OccurredAtUtc).DefaultIfEmpty(x.CreatedAtUtc).Max()))),
            new("sql", "all", Watermark(sqlEventTimes.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty().Max()))
        };
        var projectSnapshots = projectMap.Values.Select(x => x.Build()).ToArray();
        return new AlertEvaluationSnapshot(now, observations, coverage, projectSnapshots, cursorValues);
    }

    private static void AddEnvironmentEqualityObservations(ReleaseRolloutPolicy policy, IReadOnlyCollection<ReleaseComponent> required,
        IReadOnlyDictionary<(Guid ReleaseComponentId, Guid EnvironmentId), DeploymentAttempt> latestAttempts,
        ICollection<AlertConditionObservation> observations, DateTimeOffset now)
    {
        foreach (var component in required)
        {
            var left = latestAttempts.GetValueOrDefault((component.Id, policy.EnvironmentId));
            var right = latestAttempts.GetValueOrDefault((component.Id, policy.CompareAgainstEnvironmentId!.Value));
            var leftVerification = left?.Verifications.Where(IsSufficientIdentityVerification).OrderByDescending(x => x.VerifiedAtUtc).FirstOrDefault();
            var rightVerification = right?.Verifications.Where(IsSufficientIdentityVerification).OrderByDescending(x => x.VerifiedAtUtc).FirstOrDefault();
            var complete = leftVerification is not null && rightVerification is not null;
            var equal = complete && SameArtifact(leftVerification!, rightVerification!);
            observations.Add(Observation("environment-mismatch", component.ProjectComponent?.ProjectId ?? policy.Release?.ProjectId,
                AlertSourceKind.EnvironmentComparison, $"release:{policy.ReleaseId:N}:component:{component.Id:N}",
                $"{policy.EnvironmentId:N}:{policy.CompareAgainstEnvironmentId:N}", $"Diferencia de artefacto · {CleanLabel(component.ComponentNameSnapshot)}",
                "La política de rollout requiere igualdad entre ambientes.", true, complete,
                complete ? equal ? "match" : "mismatch" : "unknown", leftVerification?.VerifiedAtUtc ?? rightVerification?.VerifiedAtUtc,
                [], now));
        }
    }

    private static bool IsSufficientVerification(DeploymentVerification verification) =>
        verification.Outcome == DeploymentVerificationOutcome.Approved && verification.Evidence.Count > 0;

    private static bool IsSufficientIdentityVerification(DeploymentVerification verification) => IsSufficientVerification(verification) &&
        (!string.IsNullOrWhiteSpace(verification.ObservedArtifactVersion) || !string.IsNullOrWhiteSpace(verification.ObservedArtifactHashSha256) ||
         !string.IsNullOrWhiteSpace(verification.ObservedArtifactIdentifier));

    private static bool SameArtifact(DeploymentVerification left, DeploymentVerification right) =>
        string.Equals(left.ObservedArtifactVersion, right.ObservedArtifactVersion, StringComparison.Ordinal) &&
        string.Equals(left.ObservedArtifactHashSha256, right.ObservedArtifactHashSha256, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.ObservedArtifactIdentifier, right.ObservedArtifactIdentifier, StringComparison.Ordinal);

    private static bool ArtifactMatches(DeploymentAttempt attempt, DeploymentVerification verification) =>
        (attempt.ArtifactVersion is null || attempt.ArtifactVersion == verification.ObservedArtifactVersion) &&
        (attempt.ArtifactHashSha256 is null || attempt.ArtifactHashSha256 == verification.ObservedArtifactHashSha256) &&
        (attempt.ArtifactIdentifier is null || attempt.ArtifactIdentifier == verification.ObservedArtifactIdentifier);

    private static IEnumerable<Guid> LinkedProjectIds(GitHubRepository repository, IReadOnlyCollection<ProjectRepositoryLink> componentRepositoryLinks) =>
        repository.LocalLinks.Select(x => x.Repository?.ProjectId).Where(x => x.HasValue).Select(x => x!.Value)
            .Concat(componentRepositoryLinks.Where(link => repository.LocalLinks.Any(local => local.RepositoryId == link.RepositoryId)).Select(link => link.ProjectId)).Distinct();

    private sealed record ProjectRepositoryLink(Guid RepositoryId, Guid ProjectId);

    private static AlertConditionObservation Observation(string rule, Guid? project, AlertSourceKind source, string sourceKey,
        string scope, string title, string description, bool applicable, bool complete, string? state,
        DateTimeOffset? relevantAt, IReadOnlyCollection<string> terminals, DateTimeOffset observedAt, int grace = 0) =>
        new(rule, project, source, sourceKey, scope, title, CleanDescription(description) ?? string.Empty, applicable, complete,
            state, relevantAt, terminals, observedAt, complete ? null : "Cached source is incomplete or stale.", grace);

    private static string ConnectorState(string state, DateTimeOffset? lastSync)
    {
        if (state is nameof(JiraConnectionState.Offline) or nameof(JiraConnectionState.InvalidCredentials) or nameof(JiraConnectionState.InsufficientPermissions) or nameof(JiraConnectionState.RateLimited) or nameof(JiraConnectionState.Error) or
            nameof(GitHubConnectionState.Offline) or nameof(GitHubConnectionState.InvalidCredentials) or nameof(GitHubConnectionState.InsufficientPermissions) or nameof(GitHubConnectionState.RateLimited) or nameof(GitHubConnectionState.Error)) return state.ToLowerInvariant();
        if (lastSync is null) return "unknown";
        return "connected";
    }

    private static AlertSourceCoverageView Coverage(string source, string state, DateTimeOffset? lastSync, DateTimeOffset? observed, string? message) =>
        new(source, state, lastSync, observed, CleanDescription(message));

    private static string? Max(IEnumerable<DateTimeOffset?> values)
    {
        var value = values.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty().Max();
        return value == default ? null : value.ToString("O");
    }
    private static string? Watermark(DateTimeOffset? value) => value?.ToString("O");
    private static string? Max(IEnumerable<DateTimeOffset> values)
    {
        var value = values.DefaultIfEmpty().Max();
        return value == default ? null : value.ToString("O");
    }
    private static string NormalizeCiState(string? state) => state?.Trim().ToLowerInvariant() switch
    {
        "failure" or "failed" or "error" or "timed_out" or "cancelled" or "action_required" => "failed",
        "success" or "succeeded" or "completed" => "succeeded",
        "queued" or "in_progress" or "pending" or "expected" => "pending",
        _ => string.IsNullOrWhiteSpace(state) ? "unknown" : state.Trim().ToLowerInvariant()
    };
    private static string CleanLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Sin título";
        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length > 180 ? clean[..180] : clean;
    }
    private static string? CleanDescription(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (CheckpointContract.IsSecretLike(clean)) return "[redacted]";
        return clean.Length > 500 ? clean[..500] : clean;
    }

    private sealed class MutableProjectSnapshot(ProjectDashboardSnapshot source)
    {
        public Guid ProjectId { get; } = source.ProjectId;
        public string ProjectName { get; } = source.ProjectName;
        public int OpenJiraIssues { get; set; }
        public int StalledJiraIssues { get; set; }
        public int OpenPullRequests { get; set; }
        public int FailedCiChecks { get; set; }
        public int OpenWorkSessions { get; set; }
        public int RecentCheckpoints { get; set; }
        public int ActiveReleases { get; set; }
        public int PendingDeployments { get; set; }
        public int FailedDeployments { get; set; }
        public int PendingSqlScripts { get; set; }
        public int FailedSqlScripts { get; set; }
        public List<AlertSourceCoverageView> Coverage { get; } = [];
        public ProjectDashboardSnapshot Build() => new(ProjectId, ProjectName, OpenJiraIssues, StalledJiraIssues,
            OpenPullRequests, FailedCiChecks, OpenWorkSessions, RecentCheckpoints, ActiveReleases,
            PendingDeployments, FailedDeployments, PendingSqlScripts, FailedSqlScripts, Coverage);
    }
}
