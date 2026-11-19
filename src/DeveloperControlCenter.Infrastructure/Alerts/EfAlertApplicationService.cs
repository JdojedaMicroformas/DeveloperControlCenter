using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Application.WorkMemory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace DeveloperControlCenter.Infrastructure.Alerts;

public sealed class AlertEvaluationCoordinator
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    internal SemaphoreSlim CatalogGate { get; } = new(1, 1);
}

public sealed class EfAlertApplicationService(
    IDbContextFactory<ControlCenterDbContext> databaseFactory,
    EfAlertSnapshotProvider snapshotProvider,
    AlertEvaluationCoordinator coordinator,
    TimeProvider timeProvider) : IAlertApplicationService
{
    public async Task<IReadOnlyCollection<AlertProjectSummary>> GetProjectSummariesAsync(CancellationToken ct)
    {
        await EnsureCatalogAsync(ct);
        var snapshot = await snapshotProvider.GetSnapshotAsync(ct);
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var active = await db.Alerts.AsNoTracking().Where(x => x.State != AlertState.Resolved)
            .Join(db.AlertConditionIdentities, a => a.ConditionIdentityId, i => i.Id, (a, i) => new { i.ProjectId, a.Severity }).ToListAsync(ct);
        var completedRuns = await db.AlertEvaluationRuns.AsNoTracking().Where(x => x.Status == AlertEvaluationStatus.Completed)
            .Select(x => x.CompletedAtUtc).ToListAsync(ct);
        var lastRun = completedRuns.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty().Max();
        return snapshot.Projects.Select(p => new AlertProjectSummary(p.ProjectId, p.ProjectName,
            active.Count(x => x.ProjectId == p.ProjectId), active.Count(x => x.ProjectId == p.ProjectId && x.Severity == AlertSeverity.Critical),
            p.OpenJiraIssues, p.StalledJiraIssues, p.OpenPullRequests, p.FailedCiChecks, p.OpenWorkSessions, p.RecentCheckpoints,
            p.ActiveReleases, p.PendingDeployments, p.FailedDeployments, p.PendingSqlScripts, p.FailedSqlScripts, lastRun, p.Coverage)).ToArray();
    }

    public async Task<AlertProjectDashboard?> GetProjectDashboardAsync(Guid projectId, CancellationToken ct)
    {
        var snapshot = await snapshotProvider.GetSnapshotAsync(ct);
        var p = snapshot.Projects.SingleOrDefault(x => x.ProjectId == projectId);
        if (p is null) return null;
        var active = await ListAlertsAsync(new AlertFilter(projectId, null, null, null, null, null, null, 1, 100), ct);
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var runs = await db.AlertEvaluationRuns.AsNoTracking().Select(x => new AlertEvaluationResult(x.Id, x.Status, x.IsFullReconciliation, x.StartedAtUtc, x.CompletedAtUtc,
            x.TriggeredCount, x.ClearedCount, x.UnknownCount, x.NotApplicableCount, x.SafeError)).ToListAsync(ct);
        var run = runs.OrderByDescending(x => x.StartedAtUtc).FirstOrDefault();
        var jiraCoverage = p.Coverage.Where(x => x.SourceCode.StartsWith("jira:", StringComparison.Ordinal)).ToArray();
        var ghCoverage = p.Coverage.Where(x => x.SourceCode.StartsWith("github:", StringComparison.Ordinal)).ToArray();
        var sections = new[]
        {
            new AlertProjectSectionView("jira", "Jira", p.OpenJiraIssues, active.Items.Count(x => x.RuleCode == "jira-inactive"), jiraCoverage.Length > 0, "No hay tareas Jira disponibles.", Max(jiraCoverage.Select(x => x.LastObservedAtUtc))),
            new AlertProjectSectionView("github", "Pull requests y CI", p.OpenPullRequests + p.FailedCiChecks, active.Items.Count(x => x.RuleCode is "pr-inactive" or "ci-failed"), ghCoverage.Length > 0, "No hay datos GitHub disponibles.", Max(ghCoverage.Select(x => x.LastObservedAtUtc))),
            new AlertProjectSectionView("codex", "Sesiones Codex", p.OpenWorkSessions, active.Items.Count(x => x.RuleCode == "checkpoint-stale"), true, "No hay sesiones abiertas.", null),
            new AlertProjectSectionView("delivery", "Releases y despliegues", p.ActiveReleases + p.PendingDeployments + p.FailedDeployments, active.Items.Count(x => x.RuleCode.StartsWith("release-") || x.RuleCode.StartsWith("deployment-")), true, "No hay releases registradas.", null),
            new AlertProjectSectionView("sql", "Scripts SQL", p.PendingSqlScripts + p.FailedSqlScripts, active.Items.Count(x => x.RuleCode.StartsWith("sql-")), true, "No hay scripts en releases objetivo.", null)
        };
        return new AlertProjectDashboard(projectId, p.ProjectName, snapshot.CapturedAtUtc, p.Coverage, sections, active.Items, run);
    }

    public Task<AlertPage> GetAlertsAsync(AlertFilter filter, CancellationToken ct) => ListAlertsAsync(filter, ct);
    public async Task<AlertView?> GetAlertAsync(Guid id, CancellationToken ct)
    {
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var alert = await AlertQuery(db).SingleOrDefaultAsync(x => x.Id == id, ct);
        return alert is null ? null : View(alert, timeProvider.GetUtcNow());
    }

    public async Task<IReadOnlyCollection<AlertRuleView>> GetRulesAsync(Guid? projectId, CancellationToken ct)
    {
        await EnsureCatalogAsync(ct);
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var rules = await db.AlertRules.AsNoTracking().Include(x => x.Revisions).OrderBy(x => x.Name).ToListAsync(ct);
        var overrides = projectId.HasValue ? await db.ProjectAlertRuleOverrides.AsNoTracking()
            .Where(x => x.ProjectId == projectId).ToDictionaryAsync(x => x.AlertRuleId, ct) : new Dictionary<Guid, ProjectAlertRuleOverride>();
        return rules.Select(r =>
        {
            var rev = r.Revisions.Single(x => x.Revision == r.CurrentRevision); overrides.TryGetValue(r.Id, out var o);
            return RuleView(r, rev, o);
        }).ToArray();
    }

    public async Task<AlertRuleView> UpdateRuleAsync(string code, UpdateAlertRuleInput input, CancellationToken ct)
    {
        ValidateActor(input.ChangedBy); ValidateKey(input.IdempotencyKey);
        if (input.ThresholdMinutes is < 0 or > 525600 || input.GracePeriodMinutes is < 0 or > 525600 ||
            input.ParametersJson.Length > 4000 || CheckpointContract.IsSecretLike(input.ParametersJson)) throw new AlertValidationException("Invalid rule parameters.");
        try { using var json = JsonDocument.Parse(input.ParametersJson); } catch (JsonException) { throw new AlertValidationException("Parameters must be JSON."); }
        await EnsureCatalogAsync(ct);
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var rule = await db.AlertRules.Include(x => x.Revisions).SingleOrDefaultAsync(x => x.Code == code, ct) ?? throw new KeyNotFoundException("Rule not found.");
        var hash = Hash(new { input.IsEnabled, input.Severity, input.ThresholdMinutes, input.GracePeriodMinutes, input.ParametersJson });
        var old = rule.Revisions.SingleOrDefault(x => x.IdempotencyKey == input.IdempotencyKey);
        if (old is not null) { if (old.PayloadHash != hash) throw new AlertConflictException("Idempotency conflict."); return RuleView(rule, old); }
        var revision = new AlertRuleRevision { AlertRuleId = rule.Id, Revision = rule.CurrentRevision + 1, Severity = input.Severity,
            ThresholdMinutes = input.ThresholdMinutes, GracePeriodMinutes = input.GracePeriodMinutes, ParametersJson = input.ParametersJson,
            ChangedBy = input.ChangedBy.Trim(), IdempotencyKey = input.IdempotencyKey, PayloadHash = hash, CreatedAtUtc = timeProvider.GetUtcNow() };
        rule.IsEnabled = input.IsEnabled; rule.CurrentRevision = revision.Revision; rule.UpdatedAtUtc = timeProvider.GetUtcNow();
        db.AlertRuleRevisions.Add(revision); await db.SaveChangesAsync(ct); return RuleView(rule, revision);
    }

    public async Task SetProjectOverrideAsync(Guid projectId, string code, ProjectAlertRuleOverrideInput input, CancellationToken ct)
    {
        if (input.ThresholdMinutes is < 0 or > 525600 || input.GracePeriodMinutes is < 0 or > 525600) throw new AlertValidationException("Invalid threshold.");
        await EnsureCatalogAsync(ct); await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var rule = await db.AlertRules.SingleOrDefaultAsync(x => x.Code == code, ct) ?? throw new KeyNotFoundException("Rule not found.");
        if (!await db.Projects.AnyAsync(x => x.Id == projectId, ct)) throw new KeyNotFoundException("Project not found.");
        var row = await db.ProjectAlertRuleOverrides.FindAsync([projectId, rule.Id], ct);
        if (input.IsEnabled is null && input.Severity is null && input.ThresholdMinutes is null && input.GracePeriodMinutes is null)
        { if (row is not null) db.Remove(row); }
        else
        {
            row ??= new ProjectAlertRuleOverride { ProjectId = projectId, AlertRuleId = rule.Id };
            row.IsEnabled = input.IsEnabled; row.Severity = input.Severity; row.ThresholdMinutes = input.ThresholdMinutes;
            row.GracePeriodMinutes = input.GracePeriodMinutes; row.UpdatedAtUtc = timeProvider.GetUtcNow();
            if (db.Entry(row).State == EntityState.Detached) db.Add(row);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyCollection<AlertRolloutPolicyView>> GetRolloutPoliciesAsync(Guid? projectId, Guid? releaseId, CancellationToken ct)
    {
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var q = db.ReleaseRolloutPolicies.AsNoTracking().Include(x => x.Release).Include(x => x.Environment)
            .Include(x => x.CompareAgainstEnvironment).Include(x => x.RequiredComponents).AsQueryable();
        if (projectId.HasValue) q = q.Where(x => x.Release!.ProjectId == projectId);
        if (releaseId.HasValue) q = q.Where(x => x.ReleaseId == releaseId);
        return (await q.ToListAsync(ct)).OrderBy(x => x.TargetAtUtc).Select(PolicyView).ToArray();
    }

    public async Task<AlertRolloutPolicyView> SaveRolloutPolicyAsync(AlertRolloutPolicyInput input, CancellationToken ct)
    {
        if (input.RequiredReleaseComponentIds.Count is < 1 or > 100 || input.GracePeriodMinutes is < 0 or > 525600 ||
            input.RequireArtifactEquality != input.CompareAgainstEnvironmentId.HasValue) throw new AlertValidationException("Invalid rollout policy.");
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var release = await db.Releases.Include(x => x.Components).SingleOrDefaultAsync(x => x.Id == input.ReleaseId, ct) ?? throw new KeyNotFoundException("Release not found.");
        var env = await db.DeploymentEnvironments.SingleOrDefaultAsync(x => x.Id == input.EnvironmentId, ct) ?? throw new KeyNotFoundException("Environment not found.");
        if (env.ProjectId != release.ProjectId) throw new AlertValidationException("Environment and release must belong to the same project.");
        string? compareName = null;
        if (input.CompareAgainstEnvironmentId is Guid compareId)
        {
            var compare = await db.DeploymentEnvironments.SingleOrDefaultAsync(x => x.Id == compareId, ct) ?? throw new KeyNotFoundException("Comparison environment not found.");
            if (compare.ProjectId != release.ProjectId || compare.Id == env.Id) throw new AlertValidationException("Invalid comparison environment.");
            compareName = compare.Name;
        }
        var ids = input.RequiredReleaseComponentIds.Distinct().ToArray();
        if (ids.Length != input.RequiredReleaseComponentIds.Count || ids.Any(id => release.Components.All(c => c.Id != id))) throw new AlertValidationException("Required components must belong to the release.");
        var policy = await db.ReleaseRolloutPolicies.Include(x => x.RequiredComponents).SingleOrDefaultAsync(x => x.ReleaseId == release.Id && x.EnvironmentId == env.Id, ct);
        policy ??= new ReleaseRolloutPolicy { ReleaseId = release.Id, EnvironmentId = env.Id };
        policy.TargetAtUtc = input.TargetAtUtc.ToUniversalTime(); policy.GracePeriodMinutes = input.GracePeriodMinutes;
        policy.CompareAgainstEnvironmentId = input.CompareAgainstEnvironmentId; policy.RequireArtifactEquality = input.RequireArtifactEquality;
        policy.IsActive = input.IsActive; policy.Notes = Safe(input.Notes, 1000); policy.UpdatedAtUtc = timeProvider.GetUtcNow();
        policy.RequiredComponents.Clear(); foreach (var id in ids) policy.RequiredComponents.Add(new ReleaseRolloutComponent { ReleaseComponentId = id });
        if (db.Entry(policy).State == EntityState.Detached) db.Add(policy);
        await db.SaveChangesAsync(ct);
        return PolicyView(policy, env.Name, compareName);
    }

    public async Task DeleteRolloutPolicyAsync(Guid id, string actor, string reason, string idempotencyKey, CancellationToken ct)
    {
        ValidateActor(actor); ValidateReason(reason); ValidateKey(idempotencyKey);
        await using (var db = await databaseFactory.CreateDbContextAsync(ct))
        {
            var policy = await db.ReleaseRolloutPolicies.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Policy not found.");
            policy.IsActive = false; policy.UpdatedAtUtc = timeProvider.GetUtcNow(); policy.Notes = Safe(reason, 1000);
            await db.SaveChangesAsync(ct);
        }
        await EvaluateAsync(false, ct);
    }

    public Task<AlertView> AcknowledgeAsync(Guid id, AcknowledgeAlertInput input, CancellationToken ct) =>
        AddAlertEventAsync(id, input.Actor, input.Note, input.IdempotencyKey, AlertEventKind.Acknowledged, ct);

    public async Task<AlertView> SuppressAsync(Guid id, SuppressAlertInput input, CancellationToken ct)
    {
        ValidateActor(input.Actor); ValidateReason(input.Reason); ValidateKey(input.IdempotencyKey);
        var now = timeProvider.GetUtcNow(); var reason = Safe(input.Reason, 1000)!; var expires = input.ExpiresAtUtc?.ToUniversalTime();
        if (expires is not null && (expires <= now || expires > now.AddDays(365))) throw new AlertValidationException("Suppression expiration must be within one year.");
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var alert = await LoadAlert(db, id, ct); if (alert.State == AlertState.Resolved) throw new AlertConflictException("Resolved alert cannot be suppressed.");
        var hash = Hash(new { actor = input.Actor.Trim(), reason, expires });
        var existing = await db.AlertSuppressions.SingleOrDefaultAsync(x => x.ConditionIdentityId == alert.ConditionIdentityId && x.IdempotencyKey == input.IdempotencyKey, ct);
        if (existing is not null) { if (existing.PayloadHash != hash) throw new AlertConflictException("Idempotency conflict."); return View(alert, now); }
        if (await db.AlertSuppressions.AnyAsync(x => x.ConditionIdentityId == alert.ConditionIdentityId && x.EndedAtUtc == null, ct)) throw new AlertConflictException("Condition already suppressed.");
        var suppression = new AlertSuppression { ConditionIdentityId = alert.ConditionIdentityId, Reason = reason, CreatedBy = input.Actor.Trim(),
            IdempotencyKey = input.IdempotencyKey, PayloadHash = hash, CreatedAtUtc = now, ExpiresAtUtc = expires };
        alert.ConditionIdentity!.Suppressions.Add(suppression);
        db.AlertSuppressions.Add(suppression);
        await AddEvent(db, alert.Id, AlertEventKind.Suppressed, $"suppress:{input.IdempotencyKey}", input.Actor, reason, hash, now);
        await db.SaveChangesAsync(ct); return View(alert, now);
    }

    public async Task<AlertView> ResolveAsync(Guid id, ResolveAlertInput input, CancellationToken ct)
    {
        ValidateActor(input.Actor); ValidateReason(input.Reason); ValidateKey(input.IdempotencyKey);
        var reason = Safe(input.Reason, 1000)!; var now = timeProvider.GetUtcNow(); var key = $"resolve:{input.IdempotencyKey}";
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var alert = await LoadAlert(db, id, ct); var hash = Hash(new { actor = input.Actor.Trim(), reason });
        if (await ExistingEvent(db, alert.Id, key, hash, ct) is not null) return View(alert, now);
        if (alert.State == AlertState.Resolved) throw new AlertConflictException("Alert is already resolved.");
        alert.State = AlertState.Resolved; alert.ResolvedAtUtc = now; alert.ResolutionReason = reason; alert.ConditionIdentity!.IsSuppressedUntilClear = true;
        db.AlertSuppressions.Add(new AlertSuppression { ConditionIdentityId = alert.ConditionIdentityId, Reason = reason, CreatedBy = input.Actor.Trim(),
            IdempotencyKey = input.IdempotencyKey, PayloadHash = hash, CreatedAtUtc = now });
        await AddEvent(db, alert.Id, AlertEventKind.Resolved, key, input.Actor, reason, hash, now);
        await db.SaveChangesAsync(ct); return View(alert, now);
    }

    public async Task<AlertEvaluationResult> EvaluateAsync(bool fullReconciliation, CancellationToken ct)
    {
        await coordinator.Gate.WaitAsync(ct);
        var now = timeProvider.GetUtcNow(); var run = new AlertEvaluationRun { IsFullReconciliation = fullReconciliation, StartedAtUtc = now };
        try
        {
            await EnsureCatalogAsync(ct);
            await using var db = await databaseFactory.CreateDbContextAsync(ct);
            db.AlertEvaluationRuns.Add(run); await db.SaveChangesAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var snapshot = await snapshotProvider.GetSnapshotAsync(ct);
            var rules = await db.AlertRules.Include(x => x.Revisions).ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, ct);
            var overrides = await db.ProjectAlertRuleOverrides.AsNoTracking().ToListAsync(ct);
            var cursors = await db.AlertEvaluationCursors.ToDictionaryAsync(x => (x.SourceCode, x.ScopeKey), ct);
            var scheduledRows = await db.AlertConditionIdentities.AsNoTracking().Where(x => x.NextEvaluationAtUtc != null)
                .Select(x => new { x.DeduplicationKey, x.NextEvaluationAtUtc }).ToListAsync(ct);
            var due = scheduledRows.Where(x => x.NextEvaluationAtUtc <= now).Select(x => x.DeduplicationKey).ToHashSet(StringComparer.Ordinal);
            var process = snapshot.Conditions.Where(c => fullReconciliation || due.Contains(Fingerprint(c)) ||
                !cursors.TryGetValue((Source(c.RuleCode), "all"), out var cursor) || cursor.Watermark is null ||
                DateTimeOffset.TryParse(cursor.Watermark, out var mark) && c.ObservedAtUtc > mark).ToArray();
            var seen = snapshot.Conditions.Select(Fingerprint).ToHashSet(StringComparer.Ordinal);
            var identities = await db.AlertConditionIdentities.Include(x => x.Episodes).Include(x => x.Suppressions).ToListAsync(ct);
            var byKey = identities.ToDictionary(x => x.DeduplicationKey, StringComparer.Ordinal);
            foreach (var c in process)
            {
                if (!rules.TryGetValue(c.RuleCode, out var rule)) { run.NotApplicableCount++; continue; }
                var rev = rule.Revisions.Single(x => x.Revision == rule.CurrentRevision);
                var ov = c.ProjectId is Guid pid ? overrides.SingleOrDefault(x => x.ProjectId == pid && x.AlertRuleId == rule.Id) : null;
                if (!(ov?.IsEnabled ?? rule.IsEnabled))
                {
                    await Apply(db, byKey.GetValueOrDefault(Fingerprint(c)), c, AlertEvaluationOutcome.NotApplicable, null, run, now, ct);
                    run.NotApplicableCount++; continue;
                }
                var effective = new AlertRuleRevision { AlertRuleId = rev.AlertRuleId, Revision = rev.Revision, Severity = ov?.Severity ?? rev.Severity,
                    ThresholdMinutes = ov?.ThresholdMinutes ?? rev.ThresholdMinutes, GracePeriodMinutes = ov?.GracePeriodMinutes ?? rev.GracePeriodMinutes,
                    ParametersJson = rev.ParametersJson, ChangedBy = rev.ChangedBy, IdempotencyKey = rev.IdempotencyKey, PayloadHash = rev.PayloadHash };
                var result = AlertEvaluator.Evaluate(c, effective, now);
                await Apply(db, byKey.GetValueOrDefault(Fingerprint(c)), c, result, effective, run, now, ct); Count(run, result);
            }
            if (fullReconciliation)
                foreach (var identity in identities.Where(x => x.Episodes.Any(a => a.State != AlertState.Resolved) && !seen.Contains(x.DeduplicationKey)))
                {
                    if (!SourceComplete(identity.SourceKind, snapshot.Coverage)) { run.UnknownCount++; continue; }
                    await Resolve(db, identity, now, run.Id, "Condition no longer exists in a complete local reconciliation.");
                    run.ClearedCount++;
                }
            foreach (var identity in identities)
            foreach (var suppression in identity.Suppressions.Where(x => x.EndedAtUtc is null && x.ExpiresAtUtc <= now))
            {
                suppression.EndedAtUtc = now; suppression.EndReason = "Suppression expired.";
                AddSuppressionEvent(db, identity, suppression, AlertEventKind.SuppressionExpired, now, suppression.EndReason);
            }
            foreach (var value in snapshot.Cursors)
            {
                if (!cursors.TryGetValue((value.SourceCode, "all"), out var cursor))
                {
                    cursor = new AlertEvaluationCursor { SourceCode = value.SourceCode, ScopeKey = "all" };
                    db.AlertEvaluationCursors.Add(cursor); cursors[(value.SourceCode, "all")] = cursor;
                }
                cursor.Watermark = value.Watermark; cursor.UpdatedAtUtc = now; cursor.LastSuccessfulRunId = run.Id;
            }
            run.Status = AlertEvaluationStatus.Completed; run.CompletedAtUtc = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Result(run);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { await MarkRun(run.Id, AlertEvaluationStatus.Cancelled); throw; }
        catch { await MarkRun(run.Id, AlertEvaluationStatus.Failed); throw; }
        finally { coordinator.Gate.Release(); }
    }

    public async Task<AlertEvaluationResult?> GetLatestEvaluationAsync(CancellationToken ct)
    {
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var run = (await db.AlertEvaluationRuns.AsNoTracking().ToListAsync(ct)).OrderByDescending(x => x.StartedAtUtc).FirstOrDefault();
        return run is null ? null : Result(run);
    }

    private async Task<AlertPage> ListAlertsAsync(AlertFilter f, CancellationToken ct)
    {
        var page = Math.Max(1, f.Page); var size = Math.Clamp(f.PageSize, 1, 100);
        await using var db = await databaseFactory.CreateDbContextAsync(ct);
        var from = " FROM Alerts a JOIN AlertConditionIdentities i ON i.Id = a.ConditionIdentityId JOIN AlertRules r ON r.Id = i.AlertRuleId WHERE 1 = 1";
        var parameters = new List<SqliteParameter>();
        void Add(string predicate, string name, object value)
        {
            from += predicate;
            parameters.Add(new SqliteParameter(name, value));
        }
        if (f.ProjectId is Guid projectId) Add(" AND i.ProjectId = $projectId", "$projectId", projectId);
        if (f.State is AlertState state) Add(" AND a.State = $state", "$state", (int)state);
        if (f.Severity is AlertSeverity severity) Add(" AND a.Severity = $severity", "$severity", (int)severity);
        if (!string.IsNullOrWhiteSpace(f.RuleCode)) Add(" AND r.Code = $ruleCode", "$ruleCode", f.RuleCode.Trim());
        if (f.SourceKind is AlertSourceKind sourceKind) Add(" AND i.SourceKind = $sourceKind", "$sourceKind", (int)sourceKind);
        if (f.FromUtc is DateTimeOffset fromUtc) Add(" AND julianday(a.FirstDetectedAtUtc) >= julianday($fromUtc)", "$fromUtc", fromUtc.ToUniversalTime().ToString("O"));
        if (f.ToUtc is DateTimeOffset toUtc) Add(" AND julianday(a.FirstDetectedAtUtc) <= julianday($toUtc)", "$toUtc", toUtc.ToUniversalTime().ToString("O"));

        var countSql = "SELECT COUNT(*) AS Value" + from;
        var total = await db.Database.SqlQueryRaw<int>(countSql, parameters.Cast<object>().ToArray()).SingleAsync(ct);
        var pageParameters = parameters.Select(p => new SqliteParameter(p.ParameterName, p.Value)).Cast<object>().ToList();
        pageParameters.Add(new SqliteParameter("$limit", size));
        pageParameters.Add(new SqliteParameter("$offset", (page - 1) * size));
        var pageSql = "SELECT a.*" + from + " ORDER BY julianday(a.LastDetectedAtUtc) DESC, a.Id ASC LIMIT $limit OFFSET $offset";
        var pageRows = await db.Alerts.FromSqlRaw(pageSql, pageParameters.ToArray()).AsNoTracking()
            .Include(x => x.ConditionIdentity).ThenInclude(x => x!.AlertRule)
            .Include(x => x.Events)
            .Include(x => x.ConditionIdentity).ThenInclude(x => x!.Suppressions)
            .ToListAsync(ct);
        var items = pageRows.OrderByDescending(x => x.LastDetectedAtUtc).ThenBy(x => x.Id).ToArray();
        var now = timeProvider.GetUtcNow(); return new AlertPage(items.Select(x => View(x, now)).ToArray(), page, size, total);
    }

    private static IQueryable<Alert> AlertQuery(ControlCenterDbContext db) => db.Alerts.AsNoTracking()
        .Include(x => x.ConditionIdentity).ThenInclude(x => x!.AlertRule).Include(x => x.Events)
        .Include(x => x.ConditionIdentity).ThenInclude(x => x!.Suppressions);

    private async Task EnsureCatalogAsync(CancellationToken ct)
    {
        await coordinator.CatalogGate.WaitAsync(ct);
        try
        {
            await using var db = await databaseFactory.CreateDbContextAsync(ct);
            foreach (var d in AlertRuleCatalog.Defaults)
            {
                if (await db.AlertRules.AnyAsync(x => x.Code == d.Code, ct)) continue;
                var rule = new AlertRule { Code = d.Code, Name = d.Name, Description = d.Description, CurrentRevision = 1 };
                rule.Revisions.Add(new AlertRuleRevision { AlertRule = rule, Revision = 1, Severity = d.DefaultSeverity,
                    ThresholdMinutes = d.DefaultThresholdMinutes, GracePeriodMinutes = d.DefaultGracePeriodMinutes, ParametersJson = d.ParametersJson,
                    ChangedBy = "system", IdempotencyKey = "catalog-v1", PayloadHash = Hash(d) });
                db.AlertRules.Add(rule);
            }
            await db.SaveChangesAsync(ct);
        }
        finally { coordinator.CatalogGate.Release(); }
    }

    private async Task Apply(ControlCenterDbContext db, AlertConditionIdentity? identity, AlertConditionObservation c,
        AlertEvaluationOutcome outcome, AlertRuleRevision? revision, AlertEvaluationRun run, DateTimeOffset now, CancellationToken ct)
    {
        if (outcome == AlertEvaluationOutcome.Unknown) return;
        var key = Fingerprint(c);
        var nextEvaluation = revision is null ? null : NextEvaluation(c, revision, now);
        if (identity is null && outcome != AlertEvaluationOutcome.Triggered && nextEvaluation is null) return;
        if (identity is null)
        {
            var ruleId = await db.AlertRules.Where(x => x.Code == c.RuleCode).Select(x => x.Id).SingleAsync(ct);
            identity = new AlertConditionIdentity { AlertRuleId = ruleId, ProjectId = c.ProjectId, SourceKind = c.SourceKind,
                SourceKey = c.SourceKey, ScopeKey = c.ScopeKey, DeduplicationKey = key, UpdatedAtUtc = now };
            db.AlertConditionIdentities.Add(identity); await db.SaveChangesAsync(ct);
        }
        identity.UpdatedAtUtc = now;
        if (outcome is AlertEvaluationOutcome.Cleared or AlertEvaluationOutcome.NotApplicable)
        {
            await Resolve(db, identity, now, run.Id, outcome == AlertEvaluationOutcome.Cleared ? "Condition cleared." : "Condition withdrawn.");
            identity.NextEvaluationAtUtc = outcome == AlertEvaluationOutcome.Cleared ? nextEvaluation : null;
            identity.IsSuppressedUntilClear = false;
            foreach (var s in identity.Suppressions.Where(x => x.EndedAtUtc is null))
            {
                s.EndedAtUtc = now; s.EndReason = "Condition cleared or withdrawn.";
                AddSuppressionEvent(db, identity, s, AlertEventKind.SuppressionCleared, now, s.EndReason);
            }
            return;
        }
        if (outcome != AlertEvaluationOutcome.Triggered || revision is null) return;
        foreach (var s in identity.Suppressions.Where(x => x.EndedAtUtc is null && x.ExpiresAtUtc <= now))
        {
            s.EndedAtUtc = now; s.EndReason = "Suppression expired.";
            AddSuppressionEvent(db, identity, s, AlertEventKind.SuppressionExpired, now, s.EndReason);
        }
        if (identity.Suppressions.Any(x => x.EndedAtUtc is null) || identity.IsSuppressedUntilClear) return;
        var current = identity.Episodes.SingleOrDefault(x => x.State is AlertState.Active or AlertState.Acknowledged);
        if (current is not null)
        {
            current.LastDetectedAtUtc = now; current.Severity = revision.Severity; current.RuleRevision = revision.Revision;
            current.Title = Safe(c.Title, 200) ?? "Alerta"; current.Description = Safe(c.Description, 2000) ?? "Condición detectada.";
            identity.NextEvaluationAtUtc = null; return;
        }
        var occurrence = identity.Episodes.Select(x => x.Occurrence).DefaultIfEmpty(0).Max() + 1;
        var alert = new Alert { ConditionIdentity = identity, Occurrence = occurrence, State = AlertState.Active, Severity = revision.Severity,
            RuleRevision = revision.Revision, Title = Safe(c.Title, 200) ?? "Alerta", Description = Safe(c.Description, 2000) ?? "Condición detectada.",
            FirstDetectedAtUtc = now, LastDetectedAtUtc = now };
        alert.Events.Add(new AlertEvent { Kind = AlertEventKind.Triggered, EventKey = $"run:{run.Id:N}:trigger:{occurrence}",
            PayloadHash = Hash(new { c.RuleCode, c.SourceKey, c.ScopeKey, revision.Revision }), Actor = "system", OccurredAtUtc = now });
        db.Alerts.Add(alert); identity.NextEvaluationAtUtc = null;
    }

    private static Task Resolve(ControlCenterDbContext db, AlertConditionIdentity identity, DateTimeOffset now, Guid runId, string reason)
    {
        var alert = identity.Episodes.SingleOrDefault(x => x.State is AlertState.Active or AlertState.Acknowledged);
        if (alert is null) return Task.CompletedTask;
        alert.State = AlertState.Resolved; alert.ResolvedAtUtc = now; alert.ResolutionReason = reason;
        db.AlertEvents.Add(new AlertEvent { AlertId = alert.Id, Kind = AlertEventKind.Resolved, EventKey = $"run:{runId:N}:resolved",
            PayloadHash = Hash(new { runId, reason }), Actor = "system", Reason = reason, OccurredAtUtc = now });
        return Task.CompletedTask;
    }

    private async Task<AlertView> AddAlertEventAsync(Guid id, string actor, string? reason, string idempotencyKey, AlertEventKind kind, CancellationToken ct)
    {
        ValidateActor(actor); ValidateKey(idempotencyKey); var safeReason = Safe(reason, 1000);
        if (CheckpointContract.IsSecretLike(actor + " " + safeReason)) throw new AlertValidationException("Alert notes cannot contain secrets.");
        await using var db = await databaseFactory.CreateDbContextAsync(ct); var alert = await LoadAlert(db, id, ct);
        if (alert.State == AlertState.Resolved) throw new AlertConflictException("Resolved alert cannot be acknowledged.");
        var key = $"ack:{idempotencyKey}"; var hash = Hash(new { actor = actor.Trim(), safeReason });
        if (await ExistingEvent(db, id, key, hash, ct) is not null) return View(alert, timeProvider.GetUtcNow());
        alert.State = AlertState.Acknowledged; alert.AcknowledgedAtUtc = timeProvider.GetUtcNow(); alert.AcknowledgedBy = actor.Trim();
        await AddEvent(db, id, kind, key, actor.Trim(), safeReason, hash, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct); return View(alert, timeProvider.GetUtcNow());
    }

    private async Task MarkRun(Guid id, AlertEvaluationStatus status)
    {
        if (id == Guid.Empty) return;
        try
        {
            await using var db = await databaseFactory.CreateDbContextAsync(CancellationToken.None);
            var run = await db.AlertEvaluationRuns.SingleOrDefaultAsync(x => x.Id == id, CancellationToken.None);
            if (run is not null) { run.Status = status; run.CompletedAtUtc = timeProvider.GetUtcNow(); run.SafeError = status == AlertEvaluationStatus.Cancelled ? "Evaluation cancelled." : "Evaluation failed; details omitted."; await db.SaveChangesAsync(); }
        }
        catch { }
    }

    private static async Task<Alert> LoadAlert(ControlCenterDbContext db, Guid id, CancellationToken ct) =>
        await AlertQuery(db).AsTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Alert not found.");
    private static async Task<AlertEvent?> ExistingEvent(ControlCenterDbContext db, Guid id, string key, string hash, CancellationToken ct)
    {
        var row = await db.AlertEvents.SingleOrDefaultAsync(x => x.AlertId == id && x.EventKey == key, ct);
        if (row is not null && row.PayloadHash != hash) throw new AlertConflictException("Idempotency conflict.");
        return row;
    }
    private static Task AddEvent(ControlCenterDbContext db, Guid id, AlertEventKind kind, string key, string actor, string? reason, string hash, DateTimeOffset now)
    { db.AlertEvents.Add(new AlertEvent { AlertId = id, Kind = kind, EventKey = key, Actor = actor, Reason = reason, PayloadHash = hash, OccurredAtUtc = now }); return Task.CompletedTask; }
    private static void AddSuppressionEvent(ControlCenterDbContext db, AlertConditionIdentity identity, AlertSuppression suppression,
        AlertEventKind kind, DateTimeOffset now, string reason)
    {
        var episode = identity.Episodes.OrderByDescending(x => x.Occurrence).FirstOrDefault();
        if (episode is null) return;
        db.AlertEvents.Add(new AlertEvent { AlertId = episode.Id, Kind = kind, EventKey = $"suppression-{suppression.Id:N}-{kind}",
            PayloadHash = Hash(new { suppression.Id, kind, reason }), Actor = "system", Reason = reason, OccurredAtUtc = now });
    }
    private static string Fingerprint(AlertConditionObservation c) => Hash($"{c.RuleCode}|{c.ProjectId?.ToString("N") ?? "global"}|{c.SourceKind}|{c.SourceKey}|{c.ScopeKey}");
    private static string Source(string code) => code switch
    {
        "jira-inactive" => "jira", "pr-inactive" or "ci-failed" => "github", "checkpoint-stale" => "work",
        "release-partial" or "deployment-failed" or "deployment-unverified" or "environment-mismatch" => "deployments",
        "sql-pending" or "sql-failed" => "sql", _ => "connector"
    };
    private static bool SourceComplete(AlertSourceKind source, IReadOnlyCollection<AlertSourceCoverageView> coverage) => source switch
    {
        AlertSourceKind.JiraIssue => coverage.Any(x => x.SourceCode.StartsWith("jira:")) && coverage.Where(x => x.SourceCode.StartsWith("jira:")).All(x => x.State is "connected" or "notconfigured"),
        AlertSourceKind.GitHubCheck or AlertSourceKind.GitHubPullRequest => coverage.Any(x => x.SourceCode.StartsWith("github:")) && coverage.Where(x => x.SourceCode.StartsWith("github:")).All(x => x.State is "connected" or "notconfigured"),
        _ => true
    };
    private static DateTimeOffset? NextEvaluation(AlertConditionObservation c, AlertRuleRevision r, DateTimeOffset now)
    {
        if (c.RelevantAtUtc is null) return null;
        var minutes = c.RuleCode switch
        {
            "jira-inactive" or "pr-inactive" or "checkpoint-stale" or "sql-pending" or "release-partial" or "connector-stale" => r.ThresholdMinutes + c.CandidateGraceMinutes,
            "deployment-unverified" => r.GracePeriodMinutes + c.CandidateGraceMinutes,
            _ => -1
        };
        if (minutes < 0) return null;
        var due = c.RelevantAtUtc.Value.AddMinutes(Math.Max(0, minutes)); return due > now ? due : null;
    }
    private static void Count(AlertEvaluationRun r, AlertEvaluationOutcome o)
    {
        if (o == AlertEvaluationOutcome.Triggered) r.TriggeredCount++;
        else if (o == AlertEvaluationOutcome.Cleared) r.ClearedCount++;
        else if (o == AlertEvaluationOutcome.Unknown) r.UnknownCount++;
        else r.NotApplicableCount++;
    }
    private static void ValidateActor(string actor) { if (string.IsNullOrWhiteSpace(actor) || actor.Trim().Length > 160 || CheckpointContract.IsSecretLike(actor)) throw new AlertValidationException("A valid actor is required; secrets are not allowed."); }
    private static void ValidateReason(string reason) { if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000 || CheckpointContract.IsSecretLike(reason)) throw new AlertValidationException("A reason is required and must not contain secrets."); }
    private static void ValidateKey(string key) { if (string.IsNullOrWhiteSpace(key) || key.Trim().Length > 100) throw new AlertValidationException("A valid idempotency key is required."); }
    private static string? Safe(string? value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (CheckpointContract.IsSecretLike(text)) return "[redacted]";
        return text.Length > limit ? text[..limit] : text;
    }
    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
    private static AlertView View(Alert a, DateTimeOffset now)
    {
        var c = a.ConditionIdentity!; var suppression = c.Suppressions.Where(x => x.EndedAtUtc is null && (x.ExpiresAtUtc is null || x.ExpiresAtUtc > now)).OrderByDescending(x => x.CreatedAtUtc).FirstOrDefault();
        return new AlertView(a.Id, c.ProjectId, c.AlertRule!.Code, c.AlertRule.Name, c.SourceKey, c.ScopeKey, c.SourceKind, a.State, a.Severity,
            a.Title, a.Description, a.FirstDetectedAtUtc, a.LastDetectedAtUtc, a.AcknowledgedAtUtc, a.AcknowledgedBy, a.ResolvedAtUtc,
            suppression is not null || c.IsSuppressedUntilClear, suppression?.ExpiresAtUtc,
            a.Events.OrderBy(x => x.OccurredAtUtc).Select(x => new AlertEventView(x.Id, x.Kind, x.Actor, x.Reason, x.OccurredAtUtc)).ToArray());
    }
    private static AlertRuleView RuleView(AlertRule r, AlertRuleRevision rev, ProjectAlertRuleOverride? o = null) =>
        new(r.Id, r.Code, r.Name, r.Description, o?.IsEnabled ?? r.IsEnabled, rev.Revision, o?.Severity ?? rev.Severity,
            o?.ThresholdMinutes ?? rev.ThresholdMinutes, o?.GracePeriodMinutes ?? rev.GracePeriodMinutes, rev.ParametersJson);
    private static AlertRolloutPolicyView PolicyView(ReleaseRolloutPolicy p) => PolicyView(p, p.Environment?.Name ?? "", p.CompareAgainstEnvironment?.Name);
    private static AlertRolloutPolicyView PolicyView(ReleaseRolloutPolicy p, string env, string? compare) =>
        new(p.Id, p.ReleaseId, p.EnvironmentId, env, p.TargetAtUtc, p.GracePeriodMinutes, p.RequiredComponents.Select(x => x.ReleaseComponentId).ToArray(),
            p.CompareAgainstEnvironmentId, compare, p.RequireArtifactEquality, p.IsActive, p.Notes);
    private static AlertEvaluationResult Result(AlertEvaluationRun r) =>
        new(r.Id, r.Status, r.IsFullReconciliation, r.StartedAtUtc, r.CompletedAtUtc, r.TriggeredCount, r.ClearedCount, r.UnknownCount, r.NotApplicableCount, r.SafeError);
    private static DateTimeOffset? Max(IEnumerable<DateTimeOffset?> dates) { var x = dates.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty().Max(); return x == default ? null : x; }
}
