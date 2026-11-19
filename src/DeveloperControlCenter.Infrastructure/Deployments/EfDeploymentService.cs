using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeveloperControlCenter.Application.Deployments;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.Deployments;

public sealed class EfDeploymentService(IDbContextFactory<ControlCenterDbContext> factory, TimeProvider clock) : IDeploymentService
{
    public async Task<IReadOnlyCollection<DeploymentEnvironmentView>> GetEnvironmentsAsync(Guid projectId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.DeploymentEnvironments.AsNoTracking().Where(x => x.ProjectId == projectId).OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new DeploymentEnvironmentView(x.Id, x.ProjectId, x.Name, x.Code, x.SortOrder, x.IsActive)).ToListAsync(ct);
    }

    public async Task<DeploymentEnvironmentView> SaveEnvironmentAsync(EnvironmentInput input, CancellationToken ct)
    {
        var name = Required(input.Name, 120, "Environment name"); var code = Required(input.Code, 40, "Environment code").ToUpperInvariant();
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Projects.AnyAsync(x => x.Id == input.ProjectId, ct)) throw new KeyNotFoundException("Project not found.");
        var existing = await db.DeploymentEnvironments.SingleOrDefaultAsync(x => x.ProjectId == input.ProjectId && x.Code == code, ct);
        if (existing is null) { existing = new EnvironmentConfiguration { ProjectId = input.ProjectId, Name = name, Code = code, SortOrder = input.SortOrder }; db.Add(existing); }
        else { existing.Name = name; existing.SortOrder = input.SortOrder; }
        await db.SaveChangesAsync(ct);
        return EnvView(existing);
    }

    public async Task SetEnvironmentActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct); var item = await db.DeploymentEnvironments.FindAsync([id], ct) ?? throw new KeyNotFoundException("Environment not found.");
        item.IsActive = active; await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyCollection<DeploymentComponentView>> GetComponentsAsync(Guid projectId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var items = await db.ProjectComponents.AsNoTracking().Include(x => x.Repositories).Where(x => x.ProjectId == projectId).OrderBy(x => x.Name).ToListAsync(ct);
        return items.Select(ComponentView).ToArray();
    }

    public async Task<DeploymentComponentView> SaveComponentAsync(ComponentInput input, CancellationToken ct)
    {
        EnsureDefined(input.Kind, "Component kind"); var name = Required(input.Name, 160, "Component name"); await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Projects.AnyAsync(x => x.Id == input.ProjectId, ct)) throw new KeyNotFoundException("Project not found.");
        var entity = new ProjectComponent { ProjectId = input.ProjectId, Name = name, Kind = input.Kind, Description = SafeText(input.Description, 1000) };
        db.Add(entity); await db.SaveChangesAsync(ct); return ComponentView(entity);
    }

    public async Task<DeploymentComponentView> UpdateComponentAsync(Guid id, ComponentInput input, CancellationToken ct)
    {
        EnsureDefined(input.Kind, "Component kind"); var name = Required(input.Name, 160, "Component name"); await using var db = await factory.CreateDbContextAsync(ct);
        var component = await db.ProjectComponents.Include(x => x.Repositories).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Component not found.");
        if (component.ProjectId != input.ProjectId) throw new DeploymentValidationException("Component cannot move between projects.");
        component.Name = name; component.Kind = input.Kind; component.Description = SafeText(input.Description, 1000); await db.SaveChangesAsync(ct); return ComponentView(component);
    }

    public async Task SetComponentActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct); var component = await db.ProjectComponents.FindAsync([id], ct) ?? throw new KeyNotFoundException("Component not found.");
        component.IsActive = active; await db.SaveChangesAsync(ct);
    }

    public async Task LinkRepositoryAsync(Guid componentId, Guid repositoryId, bool remove, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var component = await db.ProjectComponents.SingleOrDefaultAsync(x => x.Id == componentId, ct) ?? throw new KeyNotFoundException("Component not found.");
        var repo = await db.Repositories.SingleOrDefaultAsync(x => x.Id == repositoryId, ct) ?? throw new KeyNotFoundException("Repository not found.");
        if (repo.ProjectId != component.ProjectId) throw new DeploymentValidationException("Repository must belong to the component project.");
        var link = await db.ProjectComponentRepositories.FindAsync([componentId, repositoryId], ct);
        if (remove) { if (link is not null) db.Remove(link); }
        else if (link is null) db.Add(new ProjectComponentRepository { ComponentId = componentId, RepositoryId = repositoryId });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyCollection<ReleaseView>> GetReleasesAsync(Guid projectId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var releases = await db.Releases.AsNoTracking().Where(x => x.ProjectId == projectId).Include(x => x.Events).Include(x => x.Components).ThenInclude(x => x.JiraIssues).ThenInclude(x => x.JiraIssue)
            .Include(x => x.Components).ThenInclude(x => x.GitHubItems).ToListAsync(ct);
        return releases.OrderByDescending(x => x.CreatedAtUtc).Select(ReleaseViewOf).ToArray();
    }

    public async Task<ReleaseView> CreateReleaseAsync(ReleaseInput input, CancellationToken ct)
    {
        var name = Required(input.Name, 160, "Release name"); var key = Required(input.IdempotencyKey, 100, "Idempotency key");
        var hash = Hash(new { input.ProjectId, name, description = SafeText(input.Description, 2000) }); await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.Releases.Include(x => x.Events).Include(x => x.Components).ThenInclude(x => x.JiraIssues).ThenInclude(x => x.JiraIssue).Include(x => x.Components).ThenInclude(x => x.GitHubItems)
            .SingleOrDefaultAsync(x => x.CreationIdempotencyKey == key, ct);
        if (existing is not null) { if (existing.CreationPayloadHash != hash) throw new DeploymentConflictException("Idempotency key was already used with different content."); return ReleaseViewOf(existing); }
        if (!await db.Projects.AnyAsync(x => x.Id == input.ProjectId, ct)) throw new KeyNotFoundException("Project not found.");
        var createdAt = clock.GetUtcNow();
        var release = new Release { ProjectId = input.ProjectId, Name = name, Description = SafeText(input.Description, 2000), CreationIdempotencyKey = key, CreationPayloadHash = hash, CreatedAtUtc = createdAt, UpdatedAtUtc = createdAt };
        release.Events.Add(new ReleaseEvent { IdempotencyKey = $"{key}:created", PayloadHash = hash, PreviousStatus = null, NewStatus = ReleaseStatus.Draft, Actor = "User", OccurredAtUtc = createdAt });
        db.Add(release); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return ReleaseViewOf(release);
    }

    public async Task<ReleaseComponentView> AddReleaseComponentAsync(Guid releaseId, ReleaseComponentInput input, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var release = await db.Releases.SingleOrDefaultAsync(x => x.Id == releaseId, ct) ?? throw new KeyNotFoundException("Release not found.");
        EnsureEditable(release); var component = await db.ProjectComponents.Include(x => x.Repositories).SingleOrDefaultAsync(x => x.Id == input.ProjectComponentId, ct) ?? throw new KeyNotFoundException("Component not found.");
        if (component.ProjectId != release.ProjectId) throw new DeploymentValidationException("Component must belong to the release project.");
        if (!component.IsActive) throw new DeploymentValidationException("Inactive components cannot be newly added to a release.");
        var existing = await db.ReleaseComponents.Include(x => x.JiraIssues).ThenInclude(x => x.JiraIssue).Include(x => x.GitHubItems)
            .SingleOrDefaultAsync(x => x.ReleaseId == releaseId && x.ProjectComponentId == component.Id, ct);
        if (existing is not null) throw new DeploymentConflictException("Component is already included in this release.");
        ValidateHash(input.ArtifactHashSha256); EnsureDefined(component.Kind, "Component kind"); var row = new ReleaseComponent { ReleaseId = releaseId, ProjectComponentId = component.Id,
            ComponentNameSnapshot = component.Name, ComponentKindSnapshot = component.Kind, SourceCommitSha = NormalizeSha(input.SourceCommitSha),
            ArtifactVersion = SafeText(input.ArtifactVersion, 200), ArtifactHashSha256 = NormalizeHash(input.ArtifactHashSha256), ArtifactIdentifier = SafeText(input.ArtifactIdentifier, 500) };
        db.Add(row); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return ReleaseComponentViewOf(row);
    }

    public async Task LinkReleaseComponentAsync(Guid releaseComponentId, ReleaseLinkInput input, CancellationToken ct)
    {
        if ((input.JiraIssueId == Guid.Empty) == (input.GitHubItemId is null)) throw new DeploymentValidationException("Provide exactly one Jira issue or GitHub item.");
        await using var db = await factory.CreateDbContextAsync(ct); var row = await db.ReleaseComponents.Include(x => x.Release).Include(x => x.ProjectComponent).ThenInclude(x => x!.Repositories).SingleOrDefaultAsync(x => x.Id == releaseComponentId, ct) ?? throw new KeyNotFoundException("Release component not found.");
        EnsureEditable(row.Release!);
        if (input.JiraIssueId != Guid.Empty)
        {
            var issue = await db.JiraIssues.SingleOrDefaultAsync(x => x.Id == input.JiraIssueId, ct) ?? throw new KeyNotFoundException("Jira issue not found.");
            var projectId = row.Release!.ProjectId;
            if (!await db.ProjectJiraIssues.AnyAsync(x => x.ProjectId == projectId && x.JiraIssueId == issue.Id, ct)
                && (issue.JiraProjectId is not { } jp || !await db.ProjectJiraProjects.AnyAsync(x => x.ProjectId == projectId && x.JiraProjectId == jp, ct)))
                throw new DeploymentValidationException("Jira issue is not associated with this project.");
            if (!await db.ReleaseComponentJiraIssues.AnyAsync(x => x.ReleaseComponentId == row.Id && x.JiraIssueId == issue.Id, ct))
                db.Add(new ReleaseComponentJiraIssue { ReleaseComponentId = row.Id, JiraIssueId = issue.Id, IssueKeySnapshot = issue.IssueKey });
        }
        else
        {
            var item = await db.GitHubItems.Include(x => x.GitHubRepository).SingleOrDefaultAsync(x => x.Id == input.GitHubItemId, ct) ?? throw new KeyNotFoundException("GitHub item not found.");
            if (!await db.RepositoryGitHubLinks.AnyAsync(x => x.RepositoryId == row.ProjectComponent!.Repositories.Select(r => r.RepositoryId).FirstOrDefault() && x.GitHubRepositoryId == item.GitHubRepositoryId, ct)
                && !await db.ProjectComponentRepositories.AnyAsync(x => x.ComponentId == row.ProjectComponentId && db.RepositoryGitHubLinks.Any(l => l.RepositoryId == x.RepositoryId && l.GitHubRepositoryId == item.GitHubRepositoryId), ct))
                throw new DeploymentValidationException("GitHub item must belong to a repository associated with this component.");
            if (!await db.ReleaseComponentGitHubItems.AnyAsync(x => x.ReleaseComponentId == row.Id && x.GitHubItemId == item.Id, ct))
                db.Add(new ReleaseComponentGitHubItem { ReleaseComponentId = row.Id, GitHubItemId = item.Id, ExternalKeySnapshot = item.ExternalKey });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<DeploymentLinkOptions> GetLinkOptionsAsync(Guid projectId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var issues = await db.JiraIssues.AsNoTracking().Where(issue =>
                db.ProjectJiraIssues.Any(link => link.ProjectId == projectId && link.JiraIssueId == issue.Id) ||
                issue.JiraProjectId != null && db.ProjectJiraProjects.Any(link => link.ProjectId == projectId && link.JiraProjectId == issue.JiraProjectId))
            .OrderBy(issue => issue.IssueKey).Select(issue => new DeploymentJiraOption(issue.Id, issue.IssueKey, issue.Summary)).ToListAsync(ct);
        var githubItems = await db.GitHubItems.AsNoTracking().Where(item => db.RepositoryGitHubLinks.Any(link => link.GitHubRepositoryId == item.GitHubRepositoryId &&
                db.ProjectComponentRepositories.Any(componentRepository => componentRepository.RepositoryId == link.RepositoryId && componentRepository.Component!.ProjectId == projectId)))
            .OrderBy(item => item.Kind).ThenBy(item => item.ExternalKey).Select(item => new DeploymentGitHubOption(item.Id, item.ExternalKey, item.Kind, item.Title)).ToListAsync(ct);
        return new DeploymentLinkOptions(issues, githubItems);
    }

    public async Task SetReleaseStatusAsync(Guid releaseId, ReleaseStatus status, string actor, string idempotencyKey, CancellationToken ct)
    {
        EnsureDefined(status, "Release status");
        actor = Required(actor, 160, "Actor"); idempotencyKey = Required(idempotencyKey, 100, "Idempotency key");
        var hash = Hash(new { status, actor }); await using var db = await factory.CreateDbContextAsync(ct); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.ReleaseEvents.SingleOrDefaultAsync(x => x.ReleaseId == releaseId && x.IdempotencyKey == idempotencyKey, ct);
        if (existing is not null) { if (existing.PayloadHash != hash) throw new DeploymentConflictException("Idempotency key was already used with different content."); return; }
        var release = await db.Releases.FindAsync([releaseId], ct) ?? throw new KeyNotFoundException("Release not found.");
        if (release.Status == ReleaseStatus.Closed) throw new DeploymentConflictException("Closed releases are immutable.");
        var allowed = release.Status switch { ReleaseStatus.Draft => status is ReleaseStatus.Active or ReleaseStatus.Cancelled, ReleaseStatus.Active => status is ReleaseStatus.Closed or ReleaseStatus.Cancelled, _ => false };
        if (!allowed) throw new DeploymentValidationException($"Invalid release transition: {release.Status} to {status}.");
        var prior = release.Status; var now = clock.GetUtcNow(); release.Status = status; release.UpdatedAtUtc = now; release.ClosedAtUtc = status == ReleaseStatus.Closed ? now : null;
        db.Add(new ReleaseEvent { ReleaseId = releaseId, IdempotencyKey = idempotencyKey, PayloadHash = hash, PreviousStatus = prior, NewStatus = status, Actor = actor, OccurredAtUtc = now });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task<DeploymentAttemptView> CreateDeploymentAsync(DeploymentInput input, CancellationToken ct)
    {
        EnsureDefined(input.Kind, "Deployment kind");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key"); var responsible = Required(input.ResponsiblePerson, 160, "Responsible person");
        ValidateHash(input.ArtifactHashSha256); var hash = Hash(new { input.ReleaseComponentId, input.EnvironmentId, input.Kind, input.RollbackSourceDeploymentId,
            sourceCommitSha = NormalizeSha(input.SourceCommitSha), artifactVersion = SafeText(input.ArtifactVersion, 200), artifactHash = NormalizeHash(input.ArtifactHashSha256),
            artifactIdentifier = SafeText(input.ArtifactIdentifier, 500), responsible, notes = SafeText(input.Notes, 2000) });
        await using var db = await factory.CreateDbContextAsync(ct); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var previous = await db.DeploymentAttempts.Include(x => x.Events).Include(x => x.Evidence).Include(x => x.Verifications).ThenInclude(x => x.Evidence)
            .SingleOrDefaultAsync(x => x.CreationIdempotencyKey == key, ct);
        if (previous is not null) { if (previous.CreationPayloadHash != hash) throw new DeploymentConflictException("Idempotency key was already used with different content."); return AttemptView(previous); }
        var rc = await db.ReleaseComponents.Include(x => x.Release).Include(x => x.ProjectComponent).ThenInclude(x => x!.Repositories)
            .SingleOrDefaultAsync(x => x.Id == input.ReleaseComponentId, ct) ?? throw new KeyNotFoundException("Release component not found.");
        EnsureDeployable(rc.Release!); var env = await db.DeploymentEnvironments.SingleOrDefaultAsync(x => x.Id == input.EnvironmentId, ct) ?? throw new KeyNotFoundException("Environment not found.");
        if (env.ProjectId != rc.Release!.ProjectId || !env.IsActive) throw new DeploymentValidationException("Environment must be active and belong to the release project.");
        DeploymentAttempt? source = null;
        if (input.Kind == DeploymentKind.Rollback)
        {
            if (input.RollbackSourceDeploymentId is null) throw new DeploymentValidationException("Rollback requires a source deployment.");
            source = await db.DeploymentAttempts.SingleOrDefaultAsync(x => x.Id == input.RollbackSourceDeploymentId, ct) ?? throw new KeyNotFoundException("Rollback source deployment not found.");
            if (source.ReleaseComponentId != rc.Id || source.EnvironmentId != env.Id) throw new DeploymentValidationException("Rollback source must target the same component and environment.");
            if (input.ArtifactVersion is null && input.ArtifactHashSha256 is null && input.ArtifactIdentifier is null) throw new DeploymentValidationException("Rollback requires an explicit target artifact identity.");
        }
        else if (input.RollbackSourceDeploymentId is not null) throw new DeploymentValidationException("Only rollback deployments may reference a source deployment.");
        var attempt = new DeploymentAttempt { ReleaseComponentId = rc.Id, EnvironmentId = env.Id, ReleaseNameSnapshot = rc.Release.Name,
            ComponentNameSnapshot = rc.ComponentNameSnapshot, EnvironmentNameSnapshot = env.Name, Kind = input.Kind, RollbackSourceDeploymentId = source?.Id,
            SourceCommitSha = NormalizeSha(input.SourceCommitSha), ArtifactVersion = SafeText(input.ArtifactVersion, 200), ArtifactHashSha256 = NormalizeHash(input.ArtifactHashSha256),
            ArtifactIdentifier = SafeText(input.ArtifactIdentifier, 500), CreationIdempotencyKey = key, CreationPayloadHash = hash, ResponsiblePerson = responsible,
            Notes = SafeText(input.Notes, 2000), CreatedAtUtc = clock.GetUtcNow() };
        attempt.Events.Add(new DeploymentEvent { IdempotencyKey = $"{key}:created", PayloadHash = hash, Kind = DeploymentEventKind.StatusChanged,
            DeclaredStatus = DeploymentDeclaredStatus.Planned, Actor = responsible, Message = "Deployment attempt created.", OccurredAtUtc = attempt.CreatedAtUtc });
        if (input.Kind == DeploymentKind.Rollback) attempt.Events.Add(new DeploymentEvent { IdempotencyKey = $"{key}:rollback", PayloadHash = hash,
            Kind = DeploymentEventKind.RollbackRecorded, Actor = responsible, Message = $"Rollback attempt references deployment {source!.Id:D}.", OccurredAtUtc = attempt.CreatedAtUtc });
        db.Add(attempt); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return AttemptView(attempt);
    }

    public async Task<DeploymentEventView> AddEventAsync(Guid deploymentId, DeploymentEventInput input, CancellationToken ct)
    {
        EnsureDefined(input.Kind, "Deployment event kind"); if (input.DeclaredStatus is { } declaredStatus) EnsureDefined(declaredStatus, "Deployment status");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key"); var actor = Required(input.Actor, 160, "Actor"); var message = SafeText(input.Message, 2000);
        var hash = Hash(new { input.Kind, input.DeclaredStatus, actor, message }); await using var db = await factory.CreateDbContextAsync(ct); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.DeploymentEvents.SingleOrDefaultAsync(x => x.DeploymentId == deploymentId && x.IdempotencyKey == key, ct);
        if (existing is not null) { if (existing.PayloadHash != hash) throw new DeploymentConflictException("Idempotency key was already used with different content."); return EventView(existing); }
        var deployment = await db.DeploymentAttempts.FindAsync([deploymentId], ct) ?? throw new KeyNotFoundException("Deployment not found.");
        if (input.Kind == DeploymentEventKind.StatusChanged)
        {
            var next = input.DeclaredStatus ?? throw new DeploymentValidationException("Status event requires a status.");
            if (!CanTransition(deployment.DeclaredStatus, next)) throw new DeploymentConflictException($"Invalid deployment transition: {deployment.DeclaredStatus} to {next}.");
            deployment.DeclaredStatus = next;
            if (next == DeploymentDeclaredStatus.Started) deployment.StartedAtUtc ??= clock.GetUtcNow();
            if (next is DeploymentDeclaredStatus.Succeeded or DeploymentDeclaredStatus.Failed or DeploymentDeclaredStatus.Cancelled) deployment.EndedAtUtc = clock.GetUtcNow();
        }
        else if (input.DeclaredStatus is not null) throw new DeploymentValidationException("Only status events accept a declared status.");
        var item = new DeploymentEvent { DeploymentId = deploymentId, IdempotencyKey = key, PayloadHash = hash, Kind = input.Kind, DeclaredStatus = input.DeclaredStatus,
            Actor = actor, Message = message, OccurredAtUtc = clock.GetUtcNow() };
        db.Add(item); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return EventView(item);
    }

    public async Task<DeploymentEvidenceView> AddEvidenceAsync(Guid deploymentId, DeploymentEvidenceInput input, CancellationToken ct)
    {
        EnsureDefined(input.Kind, "Evidence kind");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key"); var label = Required(input.Label, 200, "Evidence label"); var actor = Required(input.AddedBy, 160, "Evidence author");
        var value = SafeText(input.Value, 2048); var path = ValidateRelativePath(input.RelativePath);
        if (input.Kind == DeploymentEvidenceKind.RelativeFileReference && (input.RepositoryId is null || path is null)) throw new DeploymentValidationException("File evidence requires an associated repository and relative path.");
        if (input.Kind != DeploymentEvidenceKind.RelativeFileReference && (input.RepositoryId is not null || path is not null)) throw new DeploymentValidationException("Repository paths are only valid for file evidence.");
        if (input.Kind == DeploymentEvidenceKind.ExternalReadOnlyReference && !SafeExternalReference(value)) throw new DeploymentValidationException("External evidence must be an HTTPS GitHub or Atlassian URL.");
        if (input.Kind != DeploymentEvidenceKind.RelativeFileReference && string.IsNullOrWhiteSpace(value)) throw new DeploymentValidationException("Evidence requires a value.");
        var hash = Hash(new { input.Kind, label, value, input.RepositoryId, path, actor }); await using var db = await factory.CreateDbContextAsync(ct); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.DeploymentEvidence.SingleOrDefaultAsync(x => x.DeploymentId == deploymentId && x.IdempotencyKey == key, ct);
        if (existing is not null) { if (existing.PayloadHash != hash) throw new DeploymentConflictException("Idempotency key was already used with different content."); return EvidenceView(existing); }
        var deployment = await db.DeploymentAttempts.Include(x => x.ReleaseComponent).ThenInclude(x => x!.ProjectComponent).ThenInclude(x => x!.Repositories)
            .SingleOrDefaultAsync(x => x.Id == deploymentId, ct) ?? throw new KeyNotFoundException("Deployment not found.");
        if (input.RepositoryId is { } repositoryId && !deployment.ReleaseComponent!.ProjectComponent!.Repositories.Any(x => x.RepositoryId == repositoryId)) throw new DeploymentValidationException("Evidence repository must be associated with this component.");
        var evidence = new DeploymentEvidence { DeploymentId = deploymentId, IdempotencyKey = key, PayloadHash = hash, Kind = input.Kind, Label = label, Value = value,
            RepositoryId = input.RepositoryId, RelativePath = path, AddedBy = actor, AddedAtUtc = clock.GetUtcNow() };
        db.Add(evidence); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return EvidenceView(evidence);
    }

    public async Task<DeploymentVerificationView> AddVerificationAsync(Guid deploymentId, DeploymentVerificationInput input, CancellationToken ct)
    {
        EnsureDefined(input.Kind, "Verification kind"); EnsureDefined(input.Outcome, "Verification outcome");
        var key = Required(input.IdempotencyKey, 100, "Idempotency key"); var verifier = Required(input.VerifiedBy, 160, "Verifier");
        ValidateHash(input.ObservedArtifactHashSha256); var observedVersion = SafeText(input.ObservedArtifactVersion, 200); var observedHash = NormalizeHash(input.ObservedArtifactHashSha256);
        var observedIdentifier = SafeText(input.ObservedArtifactIdentifier, 500); var notes = SafeText(input.Notes, 2000); var evidenceIds = input.EvidenceIds ?? Array.Empty<Guid>(); var ids = evidenceIds.Distinct().Order().ToArray();
        var hash = Hash(new { input.Kind, input.Outcome, verifier, observedVersion, observedHash, observedIdentifier, notes, evidenceIds = ids });
        await using var db = await factory.CreateDbContextAsync(ct); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.DeploymentVerifications.Include(x => x.Evidence).SingleOrDefaultAsync(x => x.DeploymentId == deploymentId && x.IdempotencyKey == key, ct);
        if (existing is not null) { if (existing.PayloadHash != hash) throw new DeploymentConflictException("Idempotency key was already used with different content."); return VerificationView(existing); }
        var deployment = await db.DeploymentAttempts.SingleOrDefaultAsync(x => x.Id == deploymentId, ct) ?? throw new KeyNotFoundException("Deployment not found.");
        if (input.Kind == DeploymentVerificationKind.AuthenticatedAutomation) throw new DeploymentValidationException("Authenticated automation cannot be asserted in INC-05; no automation identity provider is configured.");
        if (ids.Length == 0 || ids.Length != evidenceIds.Count) throw new DeploymentValidationException("Verification requires one or more unique evidence records.");
        if (input.Outcome == DeploymentVerificationOutcome.Approved && observedVersion is null && observedHash is null && observedIdentifier is null)
            throw new DeploymentValidationException("An approved verification requires an observed artifact identity.");
        if (input.Outcome == DeploymentVerificationOutcome.Approved && deployment.DeclaredStatus != DeploymentDeclaredStatus.Succeeded)
            throw new DeploymentValidationException("A deployment must be declared successful before it can be verified as approved.");
        if (input.Outcome == DeploymentVerificationOutcome.Approved) EnsureObservedArtifactMatches(deployment, observedVersion, observedHash, observedIdentifier);
        var evidence = await db.DeploymentEvidence.Where(x => x.DeploymentId == deploymentId && ids.Contains(x.Id)).ToListAsync(ct);
        if (evidence.Count != ids.Length) throw new DeploymentValidationException("Verification evidence must belong to this deployment.");
        var verification = new DeploymentVerification { DeploymentId = deploymentId, IdempotencyKey = key, PayloadHash = hash, Kind = input.Kind, Outcome = input.Outcome,
            VerifiedBy = verifier, ObservedArtifactVersion = observedVersion, ObservedArtifactHashSha256 = observedHash, ObservedArtifactIdentifier = observedIdentifier,
            Notes = notes, VerifiedAtUtc = clock.GetUtcNow() };
        foreach (var item in evidence) verification.Evidence.Add(new DeploymentVerificationEvidence { EvidenceId = item.Id });
        db.Add(verification); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return VerificationView(verification);
    }

    public async Task<IReadOnlyCollection<DeploymentAttemptView>> GetHistoryAsync(Guid releaseId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var items = await db.DeploymentAttempts.AsNoTracking().Where(x => x.ReleaseComponent!.ReleaseId == releaseId).Include(x => x.Events).Include(x => x.Evidence).Include(x => x.Verifications).ThenInclude(x => x.Evidence).ToListAsync(ct);
        return items.OrderBy(x => x.CreatedAtUtc).Select(AttemptView).ToArray();
    }

    public async Task<IReadOnlyCollection<DeploymentMatrixRow>> GetMatrixAsync(Guid releaseId, IReadOnlyCollection<Guid>? environmentIds, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct); var release = await db.Releases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == releaseId, ct) ?? throw new KeyNotFoundException("Release not found.");
        var components = await db.ReleaseComponents.AsNoTracking().Where(x => x.ReleaseId == releaseId).ToListAsync(ct);
        var environments = await db.DeploymentEnvironments.AsNoTracking().Where(x => x.ProjectId == release.ProjectId && (environmentIds == null || environmentIds.Count == 0 || environmentIds.Contains(x.Id))).OrderBy(x => x.SortOrder).ToListAsync(ct);
        var attempts = await db.DeploymentAttempts.AsNoTracking().Where(x => x.ReleaseComponent!.ReleaseId == releaseId && environments.Select(e => e.Id).Contains(x.EnvironmentId))
            .Include(x => x.Verifications).ThenInclude(x => x.Evidence).ToListAsync(ct);
        var output = new List<DeploymentMatrixRow>();
        foreach (var component in components)
        foreach (var env in environments)
        {
            var rows = attempts.Where(x => x.ReleaseComponentId == component.Id && x.EnvironmentId == env.Id).OrderBy(x => x.CreatedAtUtc).ToArray();
            var latest = rows.LastOrDefault(); var successful = rows.LastOrDefault(x => x.DeclaredStatus == DeploymentDeclaredStatus.Succeeded);
            var verified = rows.SelectMany(x => x.Verifications.Where(v => v.Outcome == DeploymentVerificationOutcome.Approved && v.Evidence.Count > 0)
                    .Select(v => (Attempt: x, Verification: v))).OrderBy(x => x.Verification.VerifiedAtUtc).LastOrDefault();
            var uncertainty = latest is not null && (verified.Attempt is null || latest.Id != verified.Attempt.Id || latest.DeclaredStatus is DeploymentDeclaredStatus.Failed or DeploymentDeclaredStatus.Cancelled or DeploymentDeclaredStatus.Started or DeploymentDeclaredStatus.Planned);
            var confidence = latest is null ? DeploymentConfidence.None : uncertainty ? DeploymentConfidence.Uncertain : verified.Attempt is null ? DeploymentConfidence.Declared : verified.Verification.Kind switch
            { DeploymentVerificationKind.Manual => DeploymentConfidence.ManuallyVerified, DeploymentVerificationKind.DeclaredAutomationEvidence => DeploymentConfidence.EvidenceReported, _ => DeploymentConfidence.Uncertain };
            var reason = uncertainty ? latest!.DeclaredStatus switch { DeploymentDeclaredStatus.Failed => "A later attempt failed.", DeploymentDeclaredStatus.Cancelled => "A later attempt was cancelled.", DeploymentDeclaredStatus.Started => "A later attempt is still in progress.", _ => "The latest attempt has no subsequent sufficient approved verification." } : null;
            output.Add(new DeploymentMatrixRow(component.Id, component.ComponentNameSnapshot, component.ArtifactVersion, component.ArtifactHashSha256, env.Id, env.Name,
                latest?.Id, latest?.DeclaredStatus, latest?.ArtifactVersion, latest?.ArtifactHashSha256, successful?.Id, successful?.ArtifactVersion,
                successful?.ArtifactHashSha256,
                verified.Attempt?.Verifications.Where(v => v.Outcome == DeploymentVerificationOutcome.Approved && v.Evidence.Count > 0).OrderBy(v => v.VerifiedAtUtc).LastOrDefault()?.ObservedArtifactVersion,
                verified.Attempt?.Verifications.Where(v => v.Outcome == DeploymentVerificationOutcome.Approved && v.Evidence.Count > 0).OrderBy(v => v.VerifiedAtUtc).LastOrDefault()?.ObservedArtifactHashSha256,
                verified.Attempt is null ? null : verified.Verification.VerifiedAtUtc, confidence,
                latest is null || latest.DeclaredStatus != DeploymentDeclaredStatus.Succeeded,
                latest?.DeclaredStatus == DeploymentDeclaredStatus.Succeeded && (verified.Attempt is null || latest.Id != verified.Attempt.Id),
                uncertainty, reason));
        }
        return output;
    }

    public async Task<EnvironmentComparison> CompareAsync(Guid leftEnvironmentId, Guid rightEnvironmentId, CancellationToken ct)
    {
        if (leftEnvironmentId == rightEnvironmentId) throw new DeploymentValidationException("Choose two different environments.");
        await using var db = await factory.CreateDbContextAsync(ct); var left = await db.DeploymentEnvironments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == leftEnvironmentId, ct) ?? throw new KeyNotFoundException("Left environment not found.");
        var right = await db.DeploymentEnvironments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == rightEnvironmentId, ct) ?? throw new KeyNotFoundException("Right environment not found.");
        if (left.ProjectId != right.ProjectId) throw new DeploymentValidationException("Environments must belong to the same project.");
        var components = await db.ProjectComponents.AsNoTracking().Where(x => x.ProjectId == left.ProjectId).ToListAsync(ct);
        var attempts = await db.DeploymentAttempts.AsNoTracking().Where(x => x.ReleaseComponent!.ProjectComponent!.ProjectId == left.ProjectId && (x.EnvironmentId == left.Id || x.EnvironmentId == right.Id))
            .Include(x => x.ReleaseComponent).ThenInclude(x => x!.ProjectComponent).Include(x => x.Verifications).ThenInclude(x => x.Evidence).ToListAsync(ct);
        var rows = components.Select(component =>
        {
            var l = Effective(attempts.Where(x => x.ReleaseComponent!.ProjectComponentId == component.Id && x.EnvironmentId == left.Id));
            var r = Effective(attempts.Where(x => x.ReleaseComponent!.ProjectComponentId == component.Id && x.EnvironmentId == right.Id));
            var comparison = l.Version is null && r.Version is null
                ? l.Confidence == DeploymentConfidence.None && r.Confidence == DeploymentConfidence.None ? "No data" : "Incomplete"
                : l.Version is null || r.Version is null ? "Incomplete" : l.Version == r.Version && l.Hash == r.Hash ? "Same observed identity" : "Different observed identity";
            return new EnvironmentComparisonRow(component.Id, component.Name, l.Version, l.Hash, l.Confidence, r.Version, r.Hash, r.Confidence, comparison);
        }).ToArray();
        return new EnvironmentComparison(left.ProjectId, left.Id, left.Name, right.Id, right.Name, rows);
    }

    private static bool CanTransition(DeploymentDeclaredStatus current, DeploymentDeclaredStatus next) => current switch
    {
        DeploymentDeclaredStatus.Planned => next is DeploymentDeclaredStatus.Started or DeploymentDeclaredStatus.Cancelled or DeploymentDeclaredStatus.Failed,
        DeploymentDeclaredStatus.Started => next is DeploymentDeclaredStatus.Succeeded or DeploymentDeclaredStatus.Failed or DeploymentDeclaredStatus.Cancelled,
        _ => false
    };
    private static void EnsureEditable(Release release) { if (release.Status is ReleaseStatus.Closed or ReleaseStatus.Cancelled) throw new DeploymentConflictException("Closed or cancelled releases are immutable."); }
    private static void EnsureDeployable(Release release) { if (release.Status is ReleaseStatus.Draft or ReleaseStatus.Closed or ReleaseStatus.Cancelled) throw new DeploymentConflictException("Release must be Active to receive deployments."); }
    private static DeploymentEnvironmentView EnvView(EnvironmentConfiguration x) => new(x.Id, x.ProjectId, x.Name, x.Code, x.SortOrder, x.IsActive);
    private static DeploymentComponentView ComponentView(ProjectComponent x) => new(x.Id, x.ProjectId, x.Name, x.Kind, x.Description, x.IsActive, x.Repositories.Select(r => r.RepositoryId).ToArray());
    private static ReleaseView ReleaseViewOf(Release x) => new(x.Id, x.ProjectId, x.Name, x.Description, x.Status, x.CreatedAtUtc, x.ClosedAtUtc,
        x.Components.Select(ReleaseComponentViewOf).ToArray(), x.Events.OrderBy(e => e.OccurredAtUtc).Select(e => new ReleaseEventView(e.Id, e.PreviousStatus, e.NewStatus, e.Actor, e.OccurredAtUtc)).ToArray());
    private static ReleaseComponentView ReleaseComponentViewOf(ReleaseComponent x) => new(x.Id, x.ProjectComponentId, x.ComponentNameSnapshot, x.ComponentKindSnapshot, x.SourceCommitSha,
        x.ArtifactVersion, x.ArtifactHashSha256, x.ArtifactIdentifier, x.JiraIssues.Where(j => j.JiraIssue is not null).Select(j => j.IssueKeySnapshot ?? j.JiraIssue!.IssueKey).ToArray(), x.GitHubItems.Select(g => g.ExternalKeySnapshot).ToArray());
    private static DeploymentAttemptView AttemptView(DeploymentAttempt x) => new(x.Id, x.ReleaseComponentId, x.EnvironmentId, x.ReleaseNameSnapshot, x.ComponentNameSnapshot,
        x.EnvironmentNameSnapshot, x.Kind, x.RollbackSourceDeploymentId, x.SourceCommitSha, x.ArtifactVersion, x.ArtifactHashSha256, x.ArtifactIdentifier, x.ResponsiblePerson,
        x.DeclaredStatus, x.CreatedAtUtc, x.Events.OrderBy(e => e.OccurredAtUtc).Select(EventView).ToArray(), x.Evidence.OrderBy(e => e.AddedAtUtc).Select(EvidenceView).ToArray(),
        x.Verifications.OrderBy(v => v.VerifiedAtUtc).Select(VerificationView).ToArray());
    private static DeploymentEventView EventView(DeploymentEvent x) => new(x.Id, x.Kind, x.DeclaredStatus, x.Actor, x.Message, x.OccurredAtUtc);
    private static DeploymentEvidenceView EvidenceView(DeploymentEvidence x) => new(x.Id, x.Kind, x.Label, x.Value, x.RepositoryId, x.RelativePath, x.AddedBy, x.AddedAtUtc);
    private static DeploymentVerificationView VerificationView(DeploymentVerification x) => new(x.Id, x.Kind, x.Outcome, x.VerifiedBy, x.ObservedArtifactVersion, x.ObservedArtifactHashSha256,
        x.ObservedArtifactIdentifier, x.Notes, x.VerifiedAtUtc, x.Evidence.Select(e => e.EvidenceId).ToArray(), x.Outcome == DeploymentVerificationOutcome.Approved && x.Evidence.Count > 0);
    private static (string? Version, string? Hash, DeploymentConfidence Confidence) Effective(IEnumerable<DeploymentAttempt> source)
    {
        var attempts = source.OrderBy(x => x.CreatedAtUtc).ToArray(); var last = attempts.LastOrDefault(); if (last is null) return (null, null, DeploymentConfidence.None);
        var verification = attempts.SelectMany(x => x.Verifications.Where(v => v.Outcome == DeploymentVerificationOutcome.Approved && v.Evidence.Count > 0).Select(v => (Attempt: x, Verification: v))).OrderBy(x => x.Verification.VerifiedAtUtc).LastOrDefault();
        if (verification.Attempt is null) return (null, null, DeploymentConfidence.Uncertain);
        if (last.Id != verification.Attempt.Id || last.DeclaredStatus != DeploymentDeclaredStatus.Succeeded)
            return (verification.Verification.ObservedArtifactVersion, verification.Verification.ObservedArtifactHashSha256, DeploymentConfidence.Uncertain);
        return (verification.Verification.ObservedArtifactVersion, verification.Verification.ObservedArtifactHashSha256,
            verification.Verification.Kind == DeploymentVerificationKind.Manual ? DeploymentConfidence.ManuallyVerified : DeploymentConfidence.EvidenceReported);
    }
    private static string Required(string? value, int max, string label) { var text = value?.Trim(); if (string.IsNullOrWhiteSpace(text) || text.Length > max) throw new DeploymentValidationException($"{label} is required and must be at most {max} characters."); return SafeText(text, max)!; }
    private static void EnsureDefined<T>(T value, string label) where T : struct, Enum { if (!Enum.IsDefined(value)) throw new DeploymentValidationException($"{label} is invalid."); }
    private static string? Optional(string? value, int max) { var text = value?.Trim(); if (text is null) return null; if (text.Length == 0) return null; if (text.Length > max) throw new DeploymentValidationException($"Value exceeds {max} characters."); return text; }
    private static string? SafeText(string? value, int max)
    {
        var text = Optional(value, max); if (text is null) return null;
        if (Regex.IsMatch(text, @"(?i)(bearer\s+[a-z0-9._~+/-]+=*|-----BEGIN [A-Z ]*PRIVATE KEY-----|(?:password|passwd|token|secret)\s*[:=]|(?:gh[pousr]_[A-Za-z0-9]{20,}|eyJ[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}))")) throw new DeploymentValidationException("Content appears to contain a secret.");
        return text;
    }
    private static string? NormalizeSha(string? value) { var text = Optional(value, 128); if (text is not null && !Regex.IsMatch(text, "^[a-fA-F0-9]{7,128}$")) throw new DeploymentValidationException("Source commit must be a hexadecimal Git SHA."); return text?.ToLowerInvariant(); }
    private static string? NormalizeHash(string? value) => Optional(value, 64)?.ToLowerInvariant();
    private static void EnsureObservedArtifactMatches(DeploymentAttempt deployment, string? version, string? hash, string? identifier)
    {
        var matched = false;
        Check(deployment.ArtifactVersion, version, StringComparison.Ordinal);
        Check(deployment.ArtifactHashSha256, hash, StringComparison.OrdinalIgnoreCase);
        Check(deployment.ArtifactIdentifier, identifier, StringComparison.Ordinal);
        if (!matched) throw new DeploymentValidationException("Approved verification must observe at least one matching declared artifact identity field.");
        void Check(string? declared, string? observed, StringComparison comparison)
        {
            if (declared is null || observed is null) return;
            if (!string.Equals(declared, observed, comparison)) throw new DeploymentValidationException("Observed artifact identity conflicts with the deployment declaration.");
            matched = true;
        }
    }
    private static void ValidateHash(string? value) { if (value is not null && !Regex.IsMatch(value, "^[a-fA-F0-9]{64}$")) throw new DeploymentValidationException("Artifact SHA-256 must contain exactly 64 hexadecimal characters."); }
    private static string? ValidateRelativePath(string? value)
    {
        var path = SafeText(value, 1024)?.Replace('\\', '/'); if (path is null) return null;
        if (path.StartsWith('/') || Regex.IsMatch(path, "^[a-zA-Z]:") || path.Split('/').Any(p => p is ".." or "" or ".")) throw new DeploymentValidationException("Evidence path must be a normalized relative path without traversal.");
        return path;
    }
    private static bool SafeExternalReference(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
        (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".atlassian.net", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("api.atlassian.com", StringComparison.OrdinalIgnoreCase));
    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
}
