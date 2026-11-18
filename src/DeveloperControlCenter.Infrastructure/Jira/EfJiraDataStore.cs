using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.Jira;

public sealed class EfJiraDataStore(IDbContextFactory<ControlCenterDbContext> factory) : IJiraDataStore
{
    public async Task<JiraInstance?> GetConnectionAsync(Guid id, CancellationToken ct) { await using var db = await factory.CreateDbContextAsync(ct); return await db.JiraInstances.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct); }
    public async Task<IReadOnlyList<JiraInstance>> GetConnectionsAsync(CancellationToken ct) { await using var db = await factory.CreateDbContextAsync(ct); return await db.JiraInstances.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct); }
    public async Task SaveConnectionAsync(JiraInstance instance, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var current = await db.JiraInstances.SingleOrDefaultAsync(x => x.Id == instance.Id, ct);
        if (current is null) db.JiraInstances.Add(instance);
        else db.Entry(current).CurrentValues.SetValues(instance);
        await db.SaveChangesAsync(ct);
    }
    public async Task DeleteConnectionAsync(Guid id, CancellationToken ct) { await using var db = await factory.CreateDbContextAsync(ct); var row = await db.JiraInstances.FindAsync([id], ct); if (row is not null) { db.Remove(row); await db.SaveChangesAsync(ct); } }

    public async Task<IReadOnlyList<JiraProject>> GetProjectsAsync(Guid? localProjectId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.JiraProjects.AsNoTracking().Include(x => x.LocalProjectLinks).AsQueryable();
        if (localProjectId is Guid id) query = query.Where(x => x.LocalProjectLinks.Any(y => y.ProjectId == id));
        return await query.OrderBy(x => x.Name).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<JiraIssue>> GetIssuesAsync(JiraIssueFilter filter, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var q = db.JiraIssues.AsNoTracking().Include(x => x.JiraInstance).Include(x => x.JiraProject).ThenInclude(x => x!.LocalProjectLinks).Include(x => x.ProjectLinks).Include(x => x.RepositoryLinks).Include(x => x.WorkSessionLinks).AsQueryable();
        if (filter.JiraInstanceId is Guid instanceId) q = q.Where(x => x.JiraInstanceId == instanceId);
        if (filter.ProjectId is Guid projectId) q = q.Where(x => x.ProjectLinks.Any(y => y.ProjectId == projectId) || x.JiraProject!.LocalProjectLinks.Any(y => y.ProjectId == projectId));
        if (filter.RepositoryId is Guid repositoryId) q = q.Where(x => x.RepositoryLinks.Any(y => y.RepositoryId == repositoryId));
        if (filter.WorkSessionId is Guid sessionId) q = q.Where(x => x.WorkSessionLinks.Any(y => y.WorkSessionId == sessionId));
        if (!filter.IncludeStale) q = q.Where(x => !x.IsStale);
        if (!string.IsNullOrWhiteSpace(filter.Status)) q = q.Where(x => x.StatusName != null && x.StatusName.Contains(filter.Status));
        if (!string.IsNullOrWhiteSpace(filter.Search)) q = q.Where(x => x.IssueKey.Contains(filter.Search) || x.Summary.Contains(filter.Search) || (x.StatusName != null && x.StatusName.Contains(filter.Search)) || (x.JiraProject != null && (x.JiraProject.ProjectKey.Contains(filter.Search) || x.JiraProject.Name.Contains(filter.Search))));
        var rows = await q.ToListAsync(ct);
        return rows.OrderByDescending(x => x.JiraUpdatedAtUtc).Take(1000).ToArray();
    }

    public async Task<JiraIssue?> GetIssueAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.JiraIssues.AsNoTracking().Include(x => x.JiraInstance).Include(x => x.JiraProject).ThenInclude(x => x!.LocalProjectLinks).Include(x => x.ProjectLinks).Include(x => x.RepositoryLinks).Include(x => x.WorkSessionLinks).SingleOrDefaultAsync(x => x.Id == id, ct);
    }

    public async Task<IReadOnlyList<string>> GetManuallyLinkedIssueKeysAsync(Guid instanceId, int maximumKeys, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.JiraIssues.AsNoTracking().Where(x => x.JiraInstanceId == instanceId && (x.ProjectLinks.Count != 0 || x.RepositoryLinks.Count != 0 || x.WorkSessionLinks.Count != 0)).Select(x => x.IssueKey).Distinct().Take(maximumKeys).ToListAsync(ct);
    }

    public async Task<int> UpsertProjectsAsync(Guid instanceId, IReadOnlyCollection<JiraRemoteProject> projects, DateTimeOffset syncedAtUtc, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = projects.Select(x => x.ExternalProjectId).Distinct().ToArray();
        var existing = await db.JiraProjects.Where(x => x.JiraInstanceId == instanceId && ids.Contains(x.ExternalProjectId)).ToDictionaryAsync(x => x.ExternalProjectId, ct);
        foreach (var project in projects)
        {
            if (!existing.TryGetValue(project.ExternalProjectId, out var row)) { row = new JiraProject { JiraInstanceId = instanceId, ExternalProjectId = project.ExternalProjectId, ProjectKey = project.ProjectKey, Name = project.Name, SyncedAtUtc = syncedAtUtc }; db.JiraProjects.Add(row); existing.Add(project.ExternalProjectId, row); }
            else { row.ProjectKey = project.ProjectKey; row.Name = project.Name; row.SyncedAtUtc = syncedAtUtc; }
        }
        await db.SaveChangesAsync(ct);
        return projects.Count;
    }

    public async Task<int> UpsertIssuesAsync(Guid instanceId, IReadOnlyCollection<JiraRemoteIssue> issues, string? currentAccountId, DateTimeOffset syncedAtUtc, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = issues.Select(x => x.ExternalIssueId).Distinct().ToArray();
        var existing = await db.JiraIssues.Where(x => x.JiraInstanceId == instanceId && ids.Contains(x.ExternalIssueId)).ToDictionaryAsync(x => x.ExternalIssueId, ct);
        var projects = await db.JiraProjects.Where(x => x.JiraInstanceId == instanceId).ToDictionaryAsync(x => x.ExternalProjectId, ct);
        foreach (var remote in issues)
        {
            if (!existing.TryGetValue(remote.ExternalIssueId, out var row)) { row = new JiraIssue { JiraInstanceId = instanceId, ExternalIssueId = remote.ExternalIssueId, IssueKey = remote.IssueKey, Summary = remote.Summary }; db.JiraIssues.Add(row); existing.Add(remote.ExternalIssueId, row); }
            row.JiraProjectId = remote.ExternalProjectId is not null && projects.TryGetValue(remote.ExternalProjectId, out var project) ? project.Id : null;
            row.IssueKey = remote.IssueKey; row.Summary = Bound(remote.Summary, 1000) ?? remote.IssueKey; row.DescriptionText = Bound(remote.DescriptionText, 16000);
            row.StatusName = remote.StatusName is null ? null : Bound(remote.StatusName, 200); row.IssueTypeName = remote.IssueTypeName is null ? null : Bound(remote.IssueTypeName, 200);
            row.AssigneeAccountId = Bound(remote.AssigneeAccountId, 128); row.AssigneeDisplayName = Bound(remote.AssigneeDisplayName, 200);
            row.ReporterAccountId = Bound(remote.ReporterAccountId, 128); row.ReporterDisplayName = Bound(remote.ReporterDisplayName, 200);
            row.CreatedAtUtc = remote.CreatedAtUtc; row.JiraUpdatedAtUtc = remote.UpdatedAtUtc; row.SyncedAtUtc = syncedAtUtc; row.LastObservedAtUtc = syncedAtUtc; row.IsStale = false;
            row.IsAssignedToCurrentUser = currentAccountId is not null && string.Equals(row.AssigneeAccountId, currentAccountId, StringComparison.Ordinal);
            row.IsReportedByCurrentUser = currentAccountId is not null && string.Equals(row.ReporterAccountId, currentAccountId, StringComparison.Ordinal);
        }
        await db.SaveChangesAsync(ct);
        return issues.Count;
    }

    public async Task MarkUnseenIssuesStaleAsync(Guid instanceId, IReadOnlyCollection<string> seenExternalIds, DateTimeOffset observedAtUtc, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var seen = seenExternalIds.ToArray();
        var rows = await db.JiraIssues.Where(x => x.JiraInstanceId == instanceId && (x.IsAssignedToCurrentUser || x.IsReportedByCurrentUser || x.ProjectLinks.Any() || x.RepositoryLinks.Any() || x.WorkSessionLinks.Any()) && !seen.Contains(x.ExternalIssueId)).ToListAsync(ct);
        foreach (var row in rows) { row.IsStale = true; row.LastObservedAtUtc = observedAtUtc; }
        await db.SaveChangesAsync(ct);
    }

    public async Task SetIssueAssociationAsync(Guid issueId, JiraIssueAssociation association, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.JiraIssues.AnyAsync(x => x.Id == issueId, ct)) throw new KeyNotFoundException("The Jira issue is not in the local cache.");
        if (association.ProjectId is Guid projectId)
        {
            if (!await db.Projects.AnyAsync(x => x.Id == projectId, ct)) throw new KeyNotFoundException("Project was not found.");
            var row = await db.ProjectJiraIssues.FindAsync([projectId, issueId], ct);
            if (association.Remove && row is not null) db.Remove(row); else if (!association.Remove && row is null) db.Add(new ProjectJiraIssue { ProjectId = projectId, JiraIssueId = issueId });
        }
        if (association.RepositoryId is Guid repositoryId)
        {
            if (!await db.Repositories.AnyAsync(x => x.Id == repositoryId, ct)) throw new KeyNotFoundException("Repository was not found.");
            var row = await db.RepositoryJiraIssues.FindAsync([repositoryId, issueId], ct);
            if (association.Remove && row is not null) db.Remove(row); else if (!association.Remove && row is null) db.Add(new RepositoryJiraIssue { RepositoryId = repositoryId, JiraIssueId = issueId });
        }
        if (association.WorkSessionId is Guid workSessionId)
        {
            if (!await db.WorkSessions.AnyAsync(x => x.Id == workSessionId, ct)) throw new KeyNotFoundException("Work session was not found.");
            var row = await db.WorkSessionJiraIssues.FindAsync([workSessionId, issueId], ct);
            if (association.Remove && row is not null) db.Remove(row); else if (!association.Remove && row is null) db.Add(new WorkSessionJiraIssue { WorkSessionId = workSessionId, JiraIssueId = issueId });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task SetProjectAssociationAsync(Guid localProjectId, Guid jiraProjectId, bool remove, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Projects.AnyAsync(x => x.Id == localProjectId, ct)) throw new KeyNotFoundException("Project was not found.");
        var row = await db.ProjectJiraProjects.FindAsync([localProjectId, jiraProjectId], ct);
        if (remove && row is not null) db.Remove(row);
        else if (!remove && row is null)
        {
            if (!await db.JiraProjects.AnyAsync(x => x.Id == jiraProjectId, ct)) throw new KeyNotFoundException("Jira project was not found.");
            db.Add(new ProjectJiraProject { ProjectId = localProjectId, JiraProjectId = jiraProjectId });
        }
        await db.SaveChangesAsync(ct);
    }

    private static string? Bound(string? value, int maximum) => value is null ? null : value.Length <= maximum ? value : value[..maximum];
}
