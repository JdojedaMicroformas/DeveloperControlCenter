using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeveloperControlCenter.Application.SqlScripts;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.SqlScripts;

public sealed class EfSqlScriptApplicationService(
    IDbContextFactory<ControlCenterDbContext> contextFactory,
    ISqlScriptSourceReader sourceReader,
    TimeProvider timeProvider) : ISqlScriptApplicationService
{
    private static readonly Regex SecretPattern = new(@"(?i)(password|passwd|pwd|token|secret|api[_-]?key)\s*[:=]\s*[^\s;]+", RegexOptions.Compiled);
    private static readonly Regex SqlBodyPattern = new(@"(?is)^\s*(?:--[^\r\n]*\r?\n\s*)*(?:SELECT\b.+\bFROM\b|INSERT\b.+\bVALUES?\b|UPDATE\b.+\bSET\b|DELETE\b.+\bFROM\b|CREATE\b.+\b(?:TABLE|INDEX|VIEW|PROCEDURE|FUNCTION|DATABASE)\b|ALTER\b.+\b(?:TABLE|DATABASE)\b|DROP\b.+\b(?:TABLE|INDEX|VIEW|DATABASE)\b|EXEC(?:UTE)?\b.+;)", RegexOptions.Compiled);

    public async Task<IReadOnlyCollection<SqlScriptView>> SearchAsync(Guid? projectId, Guid? componentId, Guid? repositoryId, string? text, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.SqlScripts.AsNoTracking().AsQueryable();
        if (projectId.HasValue) query = query.Where(x => x.ProjectId == projectId);
        if (componentId.HasValue) query = query.Where(x => x.ProjectComponentId == componentId);
        if (repositoryId.HasValue) query = query.Where(x => x.Repositories.Any(r => r.RepositoryId == repositoryId));
        if (!string.IsNullOrWhiteSpace(text))
        {
            var term = text.Trim();
            query = query.Where(x => x.Name.Contains(term) || x.ScriptKey.Contains(term) || x.Repositories.Any(r => r.RelativePath.Contains(term)));
        }
        var scripts = await query.OrderBy(x => x.Name).Take(500).ToListAsync(ct);
        return await ViewsAsync(db, scripts, ct);
    }

    public async Task<SqlScriptView?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var script = await db.SqlScripts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        return script is null ? null : (await ViewsAsync(db, [script], ct)).Single();
    }

    public async Task<IReadOnlyCollection<SqlScriptRevisionView>> GetRevisionsAsync(Guid id, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var revisions = await db.SqlScriptRevisions.AsNoTracking().Where(x => x.SqlScriptId == id).ToListAsync(ct);
        return revisions.OrderBy(x => x.RecordedAtUtc)
            .Select(x => new SqlScriptRevisionView(x.Id, x.SqlScriptId, x.Sha256, x.ByteLength, x.EncodingName, x.SourcePathSnapshot, x.RecordedAtUtc)).ToArray();
    }

    public async Task<SqlScriptView> RegisterAsync(RegisterSqlScriptInput input, CancellationToken ct)
    {
        var name = Required(input.Name, 200, "Script name");
        var key = Required(input.ScriptKey, 200, "Script key");
        var idem = Required(input.IdempotencyKey, 100, "Idempotency key");
        var path = NormalizeRelativePath(input.RelativePath);
        var payloadHash = Hash(new { input.ProjectId, input.ProjectComponentId, input.RepositoryId, path, key, name });

        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.SqlScripts.SingleOrDefaultAsync(x => x.CreationIdempotencyKey == idem, ct);
        if (existing is not null)
        {
            if (existing.CreationPayloadHash != payloadHash) throw new SqlScriptConflictException("Idempotency key was reused with different content.");
            await transaction.CommitAsync(ct);
            return (await ViewsAsync(db, [existing], ct)).Single();
        }

        var repository = await db.Repositories.SingleOrDefaultAsync(x => x.Id == input.RepositoryId, ct)
            ?? throw new SqlScriptValidationException("Catalogued repository was not found.");
        if (repository.ProjectId != input.ProjectId) throw new SqlScriptValidationException("Repository must belong to the selected project.");
        if (input.ProjectComponentId is Guid componentId)
        {
            var linked = await db.ProjectComponentRepositories.AnyAsync(x => x.ComponentId == componentId && x.RepositoryId == input.RepositoryId, ct);
            var componentMatches = await db.ProjectComponents.AnyAsync(x => x.Id == componentId && x.ProjectId == input.ProjectId, ct);
            if (!linked || !componentMatches) throw new SqlScriptValidationException("Component must belong to the project and be linked to the repository.");
        }
        if (await db.SqlScripts.AnyAsync(x => x.ProjectId == input.ProjectId && x.ScriptKey == key, ct))
            throw new SqlScriptConflictException("A script with this key already exists in the project.");

        var snapshot = await sourceReader.ReadAsync(repository.Id, path, ct);
        var now = timeProvider.GetUtcNow();
        var script = new SqlScript
        {
            ProjectId = input.ProjectId, ProjectComponentId = input.ProjectComponentId, ScriptKey = key, Name = name,
            CreationIdempotencyKey = idem, CreationPayloadHash = payloadHash, CreatedAtUtc = now
        };
        var revision = NewRevision(script, snapshot, path, now);
        var source = new SqlScriptRepository
        {
            SqlScript = script, RepositoryId = repository.Id, RelativePath = path, CurrentRevision = revision,
            SourceState = SqlScriptSourceState.Current, LastScannedAtUtc = now
        };
        db.SqlScripts.Add(script);
        db.SqlScriptRevisions.Add(revision);
        db.SqlScriptRepositories.Add(source);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateException) { throw new SqlScriptConflictException("The script key, source path, or idempotency key already exists."); }
        return (await ViewsAsync(db, [script], ct)).Single();
    }

    public async Task<SqlScriptScanView> ScanAsync(Guid id, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var source = await db.SqlScriptRepositories.Include(x => x.SqlScript).Include(x => x.CurrentRevision)
            .SingleOrDefaultAsync(x => x.SqlScriptId == id, ct)
            ?? throw new SqlScriptValidationException("SQL script was not found.");
        var now = timeProvider.GetUtcNow();
        SqlScriptSourceSnapshot snapshot;
        try { snapshot = await sourceReader.ReadAsync(source.RepositoryId, source.RelativePath, ct); }
        catch (SqlScriptSourceReadException ex)
        {
            source.SourceState = ex.State;
            source.LastScannedAtUtc = now;
            source.LastScanMessage = ex.Message;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            var viewOnFailure = (await ViewsAsync(db, [source.SqlScript!], ct)).Single();
            return new SqlScriptScanView(viewOnFailure, false, null);
        }

        var revisionAdded = source.CurrentRevision?.Sha256 != snapshot.Sha256;
        if (revisionAdded)
        {
            var revision = await db.SqlScriptRevisions.SingleOrDefaultAsync(x => x.SqlScriptId == id && x.Sha256 == snapshot.Sha256, ct);
            if (revision is null)
            {
                revision = NewRevision(source.SqlScript!, snapshot, source.RelativePath, now);
                db.SqlScriptRevisions.Add(revision);
            }
            source.CurrentRevision = revision;
            source.CurrentRevisionId = revision.Id;
        }
        source.SourceState = SqlScriptSourceState.Current;
        source.LastScannedAtUtc = now;
        source.LastScanMessage = null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new SqlScriptScanView((await ViewsAsync(db, [source.SqlScript!], ct)).Single(), revisionAdded, snapshot.Sha256);
    }

    public async Task<IReadOnlyCollection<ReleaseSqlScriptView>> GetReleaseScriptsAsync(Guid releaseId, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        if (!await db.Releases.AnyAsync(x => x.Id == releaseId, ct)) throw new SqlScriptValidationException("Release was not found.");
        return await db.ReleaseSqlScripts.AsNoTracking().Where(x => x.ReleaseId == releaseId).OrderBy(x => x.Order)
            .Select(x => new ReleaseSqlScriptView(x.Id, x.ReleaseId, x.SqlScriptId, x.SqlScriptRevisionId, x.ProjectComponentId,
                x.ScriptNameSnapshot, x.SourcePathSnapshot, x.Sha256Snapshot, x.Order,
                x.Prerequisites.Select(p => p.PrerequisiteReleaseSqlScriptId).ToArray())).ToListAsync(ct);
    }

    public async Task<ReleaseSqlScriptView> IncludeInReleaseAsync(Guid releaseId, IncludeReleaseSqlScriptInput input, CancellationToken ct)
    {
        if (input.Order < 1) throw new SqlScriptValidationException("Order must be a positive integer.");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key");
        var payload = Hash(new { input.SqlScriptId, input.RevisionId, input.ProjectComponentId, input.Order });
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var prior = await db.ReleaseSqlScripts.SingleOrDefaultAsync(x => x.ReleaseId == releaseId && x.CreationIdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.CreationPayloadHash != payload) throw new SqlScriptConflictException("Idempotency key was reused with different content.");
            await transaction.CommitAsync(ct);
            return (await GetReleaseScriptsAsync(releaseId, ct)).Single(x => x.Id == prior.Id);
        }
        var release = await db.Releases.SingleOrDefaultAsync(x => x.Id == releaseId, ct) ?? throw new SqlScriptValidationException("Release was not found.");
        if (release.Status == ReleaseStatus.Closed) throw new SqlScriptConflictException("A closed release cannot change its SQL script composition.");
        var script = await db.SqlScripts.Include(x => x.Repositories).Include(x => x.Revisions).SingleOrDefaultAsync(x => x.Id == input.SqlScriptId, ct)
            ?? throw new SqlScriptValidationException("SQL script was not found.");
        var revision = script.Revisions.SingleOrDefault(x => x.Id == input.RevisionId)
            ?? throw new SqlScriptValidationException("Revision does not belong to this SQL script.");
        if (script.ProjectId != release.ProjectId) throw new SqlScriptValidationException("SQL script and release must belong to the same project.");
        if (input.ProjectComponentId is Guid componentId && !await db.ProjectComponents.AnyAsync(x => x.Id == componentId && x.ProjectId == release.ProjectId, ct))
            throw new SqlScriptValidationException("Component does not belong to the release project.");
        if (await db.ReleaseSqlScripts.AnyAsync(x => x.ReleaseId == releaseId && x.SqlScriptId == input.SqlScriptId, ct))
            throw new SqlScriptConflictException("A release can contain only one revision of a SQL script.");
        if (await db.ReleaseSqlScripts.AnyAsync(x => x.ReleaseId == releaseId && x.Order == input.Order, ct))
            throw new SqlScriptConflictException("Release SQL script order must be unique.");
        var sourcePath = script.Repositories.FirstOrDefault()?.RelativePath ?? revision.SourcePathSnapshot;
        var included = new ReleaseSqlScript
        {
            ReleaseId = releaseId, SqlScriptId = script.Id, SqlScriptRevisionId = revision.Id, ProjectComponentId = input.ProjectComponentId,
            ScriptNameSnapshot = script.Name, SourcePathSnapshot = sourcePath, Sha256Snapshot = revision.Sha256, Order = input.Order,
            CreationIdempotencyKey = key, CreationPayloadHash = payload
        };
        db.ReleaseSqlScripts.Add(included);
        await SaveOrConflictAsync(db, ct);
        await transaction.CommitAsync(ct);
        return (await GetReleaseScriptsAsync(releaseId, ct)).Single(x => x.Id == included.Id);
    }

    public async Task<ReleaseSqlScriptView> AddDependencyAsync(Guid releaseId, Guid releaseSqlScriptId, AddSqlScriptDependencyInput input, CancellationToken ct)
    {
        var key = Required(input.IdempotencyKey, 100, "Idempotency key");
        var payload = Hash(new { releaseId, releaseSqlScriptId, input.PrerequisiteReleaseSqlScriptId });
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var prior = await db.ReleaseSqlScriptDependencies.SingleOrDefaultAsync(x => x.ReleaseSqlScriptId == releaseSqlScriptId && x.IdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.PayloadHash != payload) throw new SqlScriptConflictException("Idempotency key was reused with different content.");
            await transaction.CommitAsync(ct);
            return (await GetReleaseScriptsAsync(releaseId, ct)).Single(x => x.Id == releaseSqlScriptId);
        }
        var release = await db.Releases.SingleOrDefaultAsync(x => x.Id == releaseId, ct) ?? throw new SqlScriptValidationException("Release was not found.");
        if (release.Status == ReleaseStatus.Closed) throw new SqlScriptConflictException("A closed release cannot change SQL script dependencies.");
        var dependent = await db.ReleaseSqlScripts.SingleOrDefaultAsync(x => x.Id == releaseSqlScriptId && x.ReleaseId == releaseId, ct)
            ?? throw new SqlScriptValidationException("Dependent release script was not found.");
        var prerequisite = await db.ReleaseSqlScripts.SingleOrDefaultAsync(x => x.Id == input.PrerequisiteReleaseSqlScriptId && x.ReleaseId == releaseId, ct)
            ?? throw new SqlScriptValidationException("Prerequisite must be included in the same release.");
        if (dependent.Id == prerequisite.Id) throw new SqlScriptValidationException("A script cannot depend on itself.");
        if (await DependencyPathExistsAsync(db, prerequisite.Id, dependent.Id, ct))
            throw new SqlScriptValidationException("The dependency would create a cycle.");
        if (prerequisite.Order >= dependent.Order) throw new SqlScriptValidationException("Release order must place every prerequisite before its dependent.");
        var existing = await db.ReleaseSqlScriptDependencies.SingleOrDefaultAsync(x => x.ReleaseSqlScriptId == dependent.Id && x.PrerequisiteReleaseSqlScriptId == prerequisite.Id, ct);
        if (existing is null)
        {
            db.ReleaseSqlScriptDependencies.Add(new ReleaseSqlScriptDependency
            {
                ReleaseSqlScriptId = dependent.Id, PrerequisiteReleaseSqlScriptId = prerequisite.Id,
                IdempotencyKey = key, PayloadHash = payload, CreatedAtUtc = timeProvider.GetUtcNow()
            });
            await SaveOrConflictAsync(db, ct);
        }
        else if (existing.IdempotencyKey != key) throw new SqlScriptConflictException("This dependency already exists under another idempotency key.");
        await transaction.CommitAsync(ct);
        return (await GetReleaseScriptsAsync(releaseId, ct)).Single(x => x.Id == dependent.Id);
    }

    public async Task<SqlScriptExecutionView> CreateExecutionAsync(CreateSqlScriptExecutionInput input, CancellationToken ct)
    {
        var actor = Required(input.Actor, 160, "Actor");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key");
        var declaredAt = ValidDate(input.DeclaredAtUtc);
        var payload = Hash(new { input.ReleaseSqlScriptId, input.EnvironmentId, actor, declaredAt });
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var inclusion = await db.ReleaseSqlScripts.Include(x => x.Release).SingleOrDefaultAsync(x => x.Id == input.ReleaseSqlScriptId, ct)
            ?? throw new SqlScriptValidationException("Release SQL script was not found.");
        var environment = await db.DeploymentEnvironments.SingleOrDefaultAsync(x => x.Id == input.EnvironmentId, ct)
            ?? throw new SqlScriptValidationException("Environment was not found.");
        if (inclusion.Release!.ProjectId != environment.ProjectId) throw new SqlScriptValidationException("Environment and release must belong to the same project.");
        if (inclusion.Release.Status != ReleaseStatus.Active) throw new SqlScriptConflictException("Execution declarations require an active release.");
        var previous = await db.SqlScriptExecutions.Include(x => x.Events)
            .SingleOrDefaultAsync(x => x.ReleaseSqlScriptId == input.ReleaseSqlScriptId && x.EnvironmentId == input.EnvironmentId && x.IdempotencyKey == key, ct);
        if (previous is not null)
        {
            if (previous.PayloadHash != payload) throw new SqlScriptConflictException("Idempotency key was reused with different content.");
            await transaction.CommitAsync(ct);
            return (await ExecutionViewsAsync(db, [previous], ct)).Single();
        }
        var sequence = (await db.SqlScriptExecutions.AsNoTracking()
            .Where(x => x.ReleaseSqlScriptId == input.ReleaseSqlScriptId && x.EnvironmentId == input.EnvironmentId)
            .Select(x => x.Sequence).ToListAsync(ct)).DefaultIfEmpty(0).Max() + 1;
        var now = timeProvider.GetUtcNow();
        var execution = new SqlScriptExecution
        {
            ReleaseSqlScriptId = inclusion.Id, EnvironmentId = environment.Id, IdempotencyKey = key,
            PayloadHash = payload, Actor = actor, Sequence = sequence, CapturedAtUtc = now
        };
        execution.Events.Add(new SqlScriptExecutionEvent
        {
            IdempotencyKey = key, PayloadHash = payload, State = SqlScriptExecutionState.Planned, Actor = actor,
            DeclaredAtUtc = declaredAt, CapturedAtUtc = now, Sequence = 1
        });
        db.SqlScriptExecutions.Add(execution);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateException) { throw new SqlScriptConflictException("An execution with this idempotency key already exists."); }
        return (await ExecutionViewsAsync(db, [execution], ct)).Single();
    }

    public async Task<SqlScriptExecutionEventView> AddExecutionEventAsync(Guid executionId, AddSqlScriptExecutionEventInput input, CancellationToken ct)
    {
        var actor = Required(input.Actor, 160, "Actor");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key");
        var reason = OptionalSafeText(input.Justification, 2000, "Justification");
        var declaredAt = ValidDate(input.DeclaredAtUtc);
        if (input.State is SqlScriptExecutionState.Skipped or SqlScriptExecutionState.NotApplicable && string.IsNullOrWhiteSpace(reason))
            throw new SqlScriptValidationException("Skipped and NotApplicable states require a justification.");
        var payload = Hash(new { input.State, actor, declaredAt, reason });
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var execution = await db.SqlScriptExecutions.Include(x => x.ReleaseSqlScript).ThenInclude(x => x!.Release)
            .Include(x => x.Events).SingleOrDefaultAsync(x => x.Id == executionId, ct)
            ?? throw new SqlScriptValidationException("Execution was not found.");
        var existing = execution.Events.SingleOrDefault(x => x.IdempotencyKey == key);
        if (existing is not null)
        {
            if (existing.PayloadHash != payload) throw new SqlScriptConflictException("Idempotency key was reused with different content.");
            await transaction.CommitAsync(ct);
            return EventView(existing);
        }
        var latest = execution.Events.OrderByDescending(x => x.Sequence).First();
        EnsureTransition(latest.State, input.State);
        if (input.State is SqlScriptExecutionState.Started or SqlScriptExecutionState.Succeeded)
            await EnsurePrerequisitesSucceededAsync(db, execution.ReleaseSqlScriptId, execution.EnvironmentId, ct);
        var item = new SqlScriptExecutionEvent
        {
            SqlScriptExecutionId = execution.Id, IdempotencyKey = key, PayloadHash = payload, State = input.State,
            Actor = actor, Justification = reason, DeclaredAtUtc = declaredAt, CapturedAtUtc = timeProvider.GetUtcNow(), Sequence = latest.Sequence + 1
        };
        db.SqlScriptExecutionEvents.Add(item);
        await SaveOrConflictAsync(db, ct);
        await transaction.CommitAsync(ct);
        return EventView(item);
    }

    public async Task<SqlScriptEvidenceView> AddEvidenceAsync(Guid executionId, AddSqlScriptEvidenceInput input, CancellationToken ct)
    {
        var label = Required(input.Label, 200, "Evidence label");
        var addedBy = Required(input.AddedBy, 160, "Added by");
        var value = OptionalSafeText(input.Value, 2048, "Evidence value");
        if (value is not null && SqlBodyPattern.IsMatch(value)) throw new SqlScriptValidationException("SQL statements cannot be stored as execution evidence.");
        var declaredAt = ValidDate(input.DeclaredAtUtc);
        var path = input.RelativePath is null ? null : NormalizeRelativePath(input.RelativePath);
        if (input.Kind == SqlScriptEvidenceKind.Text && string.IsNullOrWhiteSpace(value)) throw new SqlScriptValidationException("Text evidence requires a value.");
        if (input.Kind == SqlScriptEvidenceKind.RelativeFileReference && (!input.RepositoryId.HasValue || path is null))
            throw new SqlScriptValidationException("File evidence requires a repository and a safe relative path.");
        if (input.Kind == SqlScriptEvidenceKind.ExternalReference) throw new SqlScriptValidationException("External evidence references are not supported in INC-06.");
        if (input.Kind != SqlScriptEvidenceKind.RelativeFileReference && (input.RepositoryId.HasValue || path is not null))
            throw new SqlScriptValidationException("Repository paths are only valid for relative file evidence.");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key");
        var payload = Hash(new { input.Kind, label, value, input.RepositoryId, path, addedBy, declaredAt });
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var execution = await db.SqlScriptExecutions.Include(x => x.ReleaseSqlScript).ThenInclude(x => x!.SqlScript)
            .ThenInclude(x => x!.Repositories).SingleOrDefaultAsync(x => x.Id == executionId, ct)
            ?? throw new SqlScriptValidationException("Execution was not found.");
        if (input.RepositoryId is Guid repoId && !execution.ReleaseSqlScript!.SqlScript!.Repositories.Any(x => x.RepositoryId == repoId))
            throw new SqlScriptValidationException("Evidence repository must be associated with the registered script.");
        var existing = await db.SqlScriptExecutionEvidence.SingleOrDefaultAsync(x => x.SqlScriptExecutionId == executionId && x.IdempotencyKey == key, ct);
        if (existing is not null)
        {
            if (existing.PayloadHash != payload) throw new SqlScriptConflictException("Idempotency key was reused with different content.");
            await transaction.CommitAsync(ct);
            return EvidenceView(existing);
        }
        var evidence = new SqlScriptExecutionEvidence
        {
            SqlScriptExecutionId = executionId, IdempotencyKey = key, PayloadHash = payload, Kind = input.Kind,
            Label = label, Value = value, RepositoryId = input.RepositoryId, RelativePath = path, AddedBy = addedBy,
            DeclaredAtUtc = declaredAt, CapturedAtUtc = timeProvider.GetUtcNow()
        };
        db.SqlScriptExecutionEvidence.Add(evidence);
        await SaveOrConflictAsync(db, ct);
        await transaction.CommitAsync(ct);
        return EvidenceView(evidence);
    }

    public async Task<IReadOnlyCollection<SqlScriptExecutionView>> GetHistoryAsync(Guid? projectId, Guid? repositoryId, Guid? environmentId, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.SqlScriptExecutions.AsNoTracking().AsQueryable();
        if (projectId.HasValue) query = query.Where(x => x.ReleaseSqlScript!.Release!.ProjectId == projectId);
        if (repositoryId.HasValue) query = query.Where(x => x.ReleaseSqlScript!.SqlScript!.Repositories.Any(r => r.RepositoryId == repositoryId));
        if (environmentId.HasValue) query = query.Where(x => x.EnvironmentId == environmentId);
        var rows = await query.Include(x => x.Events).Include(x => x.Evidence).Include(x => x.Environment)
            .Include(x => x.ReleaseSqlScript).ThenInclude(x => x!.SqlScript).ToListAsync(ct);
        rows = rows.OrderByDescending(x => x.CapturedAtUtc).Take(500).ToList();
        return await ExecutionViewsAsync(db, rows, ct);
    }

    public async Task<IReadOnlyCollection<SqlScriptEnvironmentRow>> GetEnvironmentStatusAsync(Guid releaseId, Guid environmentId, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var release = await db.Releases.SingleOrDefaultAsync(x => x.Id == releaseId, ct) ?? throw new SqlScriptValidationException("Release was not found.");
        var environment = await db.DeploymentEnvironments.SingleOrDefaultAsync(x => x.Id == environmentId, ct)
            ?? throw new SqlScriptValidationException("Environment was not found.");
        if (environment.ProjectId != release.ProjectId) throw new SqlScriptValidationException("Environment and release must belong to the same project.");
        var inclusions = await db.ReleaseSqlScripts.Include(x => x.Prerequisites).Where(x => x.ReleaseId == releaseId).OrderBy(x => x.Order).ToListAsync(ct);
        var executions = await db.SqlScriptExecutions.Include(x => x.Events).Where(x => x.EnvironmentId == environmentId && inclusions.Select(i => i.Id).Contains(x.ReleaseSqlScriptId)).ToListAsync(ct);
        var latestByInclusion = executions.GroupBy(x => x.ReleaseSqlScriptId).ToDictionary(g => g.Key,
            g => g.OrderByDescending(e => e.Sequence).First());
        var rows = new List<SqlScriptEnvironmentRow>();
        foreach (var inclusion in inclusions)
        {
            latestByInclusion.TryGetValue(inclusion.Id, out var latestExecution);
            var latestEvent = latestExecution?.Events.OrderByDescending(x => x.Sequence).FirstOrDefault();
            var dependenciesSatisfied = true;
            foreach (var prerequisite in inclusion.Prerequisites)
            {
                if (!latestByInclusion.TryGetValue(prerequisite.PrerequisiteReleaseSqlScriptId, out var prerequisiteExecution) ||
                    prerequisiteExecution.Events.OrderByDescending(x => x.Sequence).FirstOrDefault()?.State != SqlScriptExecutionState.Succeeded)
                { dependenciesSatisfied = false; break; }
            }
            var state = latestEvent?.State;
            var pending = state is null or SqlScriptExecutionState.Planned or SqlScriptExecutionState.Started or SqlScriptExecutionState.Failed or SqlScriptExecutionState.Cancelled or SqlScriptExecutionState.Skipped;
            var uncertain = state is SqlScriptExecutionState.Planned or SqlScriptExecutionState.Started or SqlScriptExecutionState.Failed or SqlScriptExecutionState.Cancelled or SqlScriptExecutionState.Skipped;
            rows.Add(new SqlScriptEnvironmentRow(inclusion.Id, inclusion.SqlScriptId, inclusion.SqlScriptRevisionId,
                inclusion.ScriptNameSnapshot, inclusion.Sha256Snapshot, inclusion.Order, environment.Id, environment.Name,
                state, latestEvent?.DeclaredAtUtc, latestEvent?.CapturedAtUtc, pending, uncertain, dependenciesSatisfied,
                dependenciesSatisfied ? null : "One or more prerequisite script revisions have no latest Succeeded declaration in this environment."));
        }
        return rows;
    }

    private static SqlScriptRevision NewRevision(SqlScript script, SqlScriptSourceSnapshot snapshot, string path, DateTimeOffset now) => new()
    { SqlScript = script, Sha256 = snapshot.Sha256, ByteLength = snapshot.ByteLength, EncodingName = snapshot.EncodingName, SourcePathSnapshot = path, RecordedAtUtc = now };

    private async Task<IReadOnlyCollection<SqlScriptView>> ViewsAsync(ControlCenterDbContext db, IReadOnlyCollection<SqlScript> scripts, CancellationToken ct)
    {
        var ids = scripts.Select(x => x.Id).ToArray();
        var sources = await db.SqlScriptRepositories.AsNoTracking().Include(x => x.Repository).Include(x => x.CurrentRevision)
            .Where(x => ids.Contains(x.SqlScriptId)).ToListAsync(ct);
        return scripts.Select(x =>
        {
            var source = sources.FirstOrDefault(r => r.SqlScriptId == x.Id);
            return new SqlScriptView(x.Id, x.ProjectId, x.ProjectComponentId, x.ScriptKey, x.Name, x.IsActive,
                source?.RepositoryId ?? Guid.Empty, source?.Repository?.Path ?? string.Empty, source?.RelativePath ?? string.Empty,
                source?.SourceState ?? SqlScriptSourceState.Unavailable, source?.CurrentRevisionId, source?.CurrentRevision?.Sha256,
                source?.LastScannedAtUtc, source?.LastScanMessage);
        }).ToArray();
    }

    private async Task<IReadOnlyCollection<SqlScriptExecutionView>> ExecutionViewsAsync(ControlCenterDbContext db, IReadOnlyCollection<SqlScriptExecution> executions, CancellationToken ct)
    {
        var ids = executions.Select(x => x.Id).ToArray();
        var details = await db.SqlScriptExecutions.AsNoTracking().Include(x => x.Environment).Include(x => x.Events).Include(x => x.Evidence)
            .Include(x => x.ReleaseSqlScript).ThenInclude(x => x!.SqlScript).Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        return details.Select(x =>
        {
            var events = x.Events.OrderBy(e => e.Sequence).Select(EventView).ToArray();
            return new SqlScriptExecutionView(x.Id, x.ReleaseSqlScriptId, x.EnvironmentId, x.Environment?.Name ?? string.Empty,
                x.ReleaseSqlScript?.ScriptNameSnapshot ?? string.Empty, x.ReleaseSqlScript?.Sha256Snapshot ?? string.Empty, x.Actor,
                x.Sequence, x.CapturedAtUtc, events.LastOrDefault()?.State ?? SqlScriptExecutionState.Planned, events, x.Evidence.OrderBy(e => e.CapturedAtUtc).Select(EvidenceView).ToArray());
        }).ToArray();
    }

    private async Task<bool> DependencyPathExistsAsync(ControlCenterDbContext db, Guid start, Guid target, CancellationToken ct)
    {
        var edges = await db.ReleaseSqlScriptDependencies.AsNoTracking().ToListAsync(ct);
        var visited = new HashSet<Guid>();
        var stack = new Stack<Guid>(); stack.Push(start);
        while (stack.TryPop(out var current))
        {
            if (!visited.Add(current)) continue;
            if (current == target) return true;
            foreach (var prerequisite in edges.Where(x => x.ReleaseSqlScriptId == current)) stack.Push(prerequisite.PrerequisiteReleaseSqlScriptId);
        }
        return false;
    }

    private async Task EnsurePrerequisitesSucceededAsync(ControlCenterDbContext db, Guid releaseSqlScriptId, Guid environmentId, CancellationToken ct)
    {
        var prerequisiteIds = await db.ReleaseSqlScriptDependencies.AsNoTracking().Where(x => x.ReleaseSqlScriptId == releaseSqlScriptId)
            .Select(x => x.PrerequisiteReleaseSqlScriptId).ToListAsync(ct);
        foreach (var prerequisiteId in prerequisiteIds)
        {
            var attempts = await db.SqlScriptExecutions.Include(x => x.Events)
                .Where(x => x.ReleaseSqlScriptId == prerequisiteId && x.EnvironmentId == environmentId)
                .ToListAsync(ct);
            var lastExecution = attempts.OrderByDescending(x => x.Sequence).FirstOrDefault();
            if (lastExecution?.Events.OrderByDescending(x => x.Sequence).FirstOrDefault()?.State != SqlScriptExecutionState.Succeeded)
                throw new SqlScriptConflictException("All prerequisite script revisions must have a latest Succeeded declaration in this environment first.");
        }
    }

    private async Task SaveOrConflictAsync(ControlCenterDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new SqlScriptConflictException("A unique key or reference constraint was violated."); }
    }

    private static void EnsureTransition(SqlScriptExecutionState previous, SqlScriptExecutionState next)
    {
        var valid = previous switch
        {
            SqlScriptExecutionState.Planned => next is SqlScriptExecutionState.Started or SqlScriptExecutionState.Skipped or SqlScriptExecutionState.NotApplicable,
            SqlScriptExecutionState.Started => next is SqlScriptExecutionState.Succeeded or SqlScriptExecutionState.Failed or SqlScriptExecutionState.Cancelled or SqlScriptExecutionState.Skipped,
            _ => false
        };
        if (!valid) throw new SqlScriptConflictException($"Invalid SQL script execution transition from {previous} to {next}.");
    }

    private static string NormalizeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':') || path.Contains('\0'))
            throw new SqlScriptValidationException("A safe relative .sql file path is required.");
        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(x => x is "." or "..")) throw new SqlScriptValidationException("Path traversal is not allowed.");
        var normalized = string.Join('/', segments);
        if (!string.Equals(Path.GetExtension(normalized), ".sql", StringComparison.OrdinalIgnoreCase) || normalized.Length > 1024)
            throw new SqlScriptValidationException("Only relative .sql paths up to 1024 characters are supported.");
        return normalized;
    }

    private static string Required(string? value, int maximum, string label)
    {
        var result = value?.Trim();
        if (string.IsNullOrWhiteSpace(result) || result.Length > maximum) throw new SqlScriptValidationException($"{label} is required and limited to {maximum} characters.");
        if (SecretPattern.IsMatch(result)) throw new SqlScriptValidationException($"{label} appears to contain a secret and was rejected.");
        return result;
    }

    private static string? OptionalSafeText(string? value, int maximum, string label)
    {
        var result = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (result?.Length > maximum) throw new SqlScriptValidationException($"{label} exceeds the {maximum} character limit.");
        if (result is not null && SecretPattern.IsMatch(result)) throw new SqlScriptValidationException($"{label} appears to contain a secret and was rejected.");
        return result;
    }

    private static DateTimeOffset ValidDate(DateTimeOffset value)
    {
        if (value == default) throw new SqlScriptValidationException("A declared event date is required.");
        return value.ToUniversalTime();
    }

    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
    private static SqlScriptExecutionEventView EventView(SqlScriptExecutionEvent x) => new(x.Id, x.State, x.Actor, x.Justification, x.DeclaredAtUtc, x.CapturedAtUtc);
    private static SqlScriptEvidenceView EvidenceView(SqlScriptExecutionEvidence x) => new(x.Id, x.Kind, x.Label, x.Value, x.RepositoryId, x.RelativePath, x.AddedBy, x.DeclaredAtUtc, x.CapturedAtUtc);
}
