using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class AlertsApiTests
{
    private readonly ITestOutputHelper output;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public AlertsApiTests(ITestOutputHelper output) => this.output = output;
    [Fact]
    public async Task Evaluation_is_local_idempotent_and_recoverable_after_host_restart()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-restart");
        var dbPath = Path.Combine(root, "alerts.db");
        try
        {
            AlertEvaluationResult first;
            using (var factory = new AlertsFactory(dbPath))
            using (var client = factory.CreateClient())
            {
                var response = await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
                response.EnsureSuccessStatusCode();
                first = (await response.Content.ReadFromJsonAsync<AlertEvaluationResult>(JsonOptions))!;
                Assert.Equal("Completed", first.Status.ToString());
                var rules = await client.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", JsonOptions);
                Assert.Equal(11, rules!.Length);
                var concurrent = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null)));
                Assert.All(concurrent, result => Assert.Equal(System.Net.HttpStatusCode.OK, result.StatusCode));
            }

            using (var restarted = new AlertsFactory(dbPath))
            using (var client = restarted.CreateClient())
            {
                var latest = await client.GetFromJsonAsync<AlertEvaluationResult>("/api/alerts/evaluation/latest", JsonOptions);
                var recoveredRules = await client.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", JsonOptions);
                Assert.NotNull(latest);
                Assert.NotEqual(Guid.Empty, latest.RunId);
                Assert.Equal(11, recoveredRules!.Length);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Rule_changes_are_revisioned_and_reject_reused_idempotency_key_with_different_payload()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-rules");
        try
        {
            using var factory = new AlertsFactory(Path.Combine(root, "alerts.db"));
            using var client = factory.CreateClient();
            var original = (await client.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", JsonOptions))!.First(x => x.Code == "ci-failed");
            var payload = new UpdateAlertRuleInput(original.IsEnabled, original.Severity, original.ThresholdMinutes,
                original.GracePeriodMinutes, original.ParametersJson, "test-user", "stable-key");
            var first = await client.PutAsJsonAsync("/api/alert-rules/ci-failed", payload, JsonOptions);
            first.EnsureSuccessStatusCode();
            var replay = await client.PutAsJsonAsync("/api/alert-rules/ci-failed", payload, JsonOptions);
            replay.EnsureSuccessStatusCode();
            Assert.Equal(2, (await replay.Content.ReadFromJsonAsync<AlertRuleView>(JsonOptions))!.Revision);
            var conflict = await client.PutAsJsonAsync("/api/alert-rules/ci-failed", payload with { ThresholdMinutes = 5 }, JsonOptions);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Unknown_preserves_active_episode_and_a_cleared_condition_starts_a_new_episode()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-episodes");
        var dbPath = Path.Combine(root, "alerts.db");
        try
        {
            using var factory = new AlertsFactory(dbPath);
            using var client = factory.CreateClient();
            Guid issueId;
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var now = DateTimeOffset.UtcNow;
                var project = new Project { Name = "Alert certification" };
                var instance = new JiraInstance { Name = "Test connection", SiteUrl = "https://example.atlassian.net", State = JiraConnectionState.Connected, LastSuccessfulSyncAtUtc = now };
                var jiraProject = new JiraProject { JiraInstance = instance, ExternalProjectId = "100", ProjectKey = "CERT", Name = "Certification" };
                var issue = new JiraIssue { JiraInstance = instance, JiraProject = jiraProject, ExternalIssueId = "123", IssueKey = "CERT-1",
                    Summary = "Aged issue", StatusName = "Open", JiraUpdatedAtUtc = now.AddDays(-8), SyncedAtUtc = now, LastObservedAtUtc = now };
                jiraProject.LocalProjectLinks.Add(new ProjectJiraProject { Project = project });
                db.Projects.Add(project); db.JiraInstances.Add(instance); db.JiraProjects.Add(jiraProject); db.JiraIssues.Add(issue);
                await db.SaveChangesAsync(); issueId = issue.Id;
            }

            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            var active = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Active", JsonOptions);
            Assert.Equal(1, active!.TotalCount);
            var occurrenceId = Assert.Single(active.Items).Id;
            var acknowledgement = new AcknowledgeAlertInput("reviewer", "Reviewed; awaiting source refresh", "acknowledge-once");
            var ackResponse = await client.PostAsJsonAsync($"/api/alerts/{occurrenceId}/acknowledgement", acknowledgement, JsonOptions);
            ackResponse.EnsureSuccessStatusCode();
            Assert.Equal(AlertState.Acknowledged, (await ackResponse.Content.ReadFromJsonAsync<AlertView>(JsonOptions))!.State);
            (await client.PostAsJsonAsync($"/api/alerts/{occurrenceId}/acknowledgement", acknowledgement, JsonOptions)).EnsureSuccessStatusCode();
            var ackConflict = await client.PostAsJsonAsync($"/api/alerts/{occurrenceId}/acknowledgement", acknowledgement with { Note = "Different content" }, JsonOptions);
            Assert.Equal(HttpStatusCode.Conflict, ackConflict.StatusCode);
            var suppression = new SuppressAlertInput("reviewer", "Known maintenance window", null, "suppress-once");
            var suppressedResponse = await client.PostAsJsonAsync($"/api/alerts/{occurrenceId}/suppression", suppression, JsonOptions);
            suppressedResponse.EnsureSuccessStatusCode();
            Assert.True((await suppressedResponse.Content.ReadFromJsonAsync<AlertView>(JsonOptions))!.IsSuppressed);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var issue = await db.JiraIssues.FindAsync(issueId);
                issue!.IsStale = true;
                await db.SaveChangesAsync();
            }
            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            active = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Acknowledged", JsonOptions);
            Assert.Equal(1, active!.TotalCount);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var issue = await db.JiraIssues.FindAsync(issueId);
                issue!.IsStale = false; issue.StatusName = "Done";
                await db.SaveChangesAsync();
            }
            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            var resolved = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Resolved", JsonOptions);
            Assert.Equal(1, resolved!.TotalCount);
            var resolvedEpisode = Assert.Single(resolved.Items);
            Assert.Equal(occurrenceId, resolvedEpisode.Id);
            Assert.Contains(resolvedEpisode.Events, e => e.Kind == AlertEventKind.SuppressionCleared);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var issue = await db.JiraIssues.FindAsync(issueId);
                issue!.StatusName = "Open"; issue.JiraUpdatedAtUtc = DateTimeOffset.UtcNow.AddDays(-8);
                await db.SaveChangesAsync();
            }
            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            active = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Active", JsonOptions);
            resolved = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Resolved", JsonOptions);
            Assert.Equal(1, active!.TotalCount);
            Assert.Equal(1, resolved!.TotalCount);
            var recurrence = Assert.Single(active.Items);
            Assert.NotEqual(occurrenceId, recurrence.Id);
            var resolution = await client.PostAsJsonAsync($"/api/alerts/{recurrence.Id}/resolution",
                new ResolveAlertInput("reviewer", "Manually closed after investigation", "resolve-once"), JsonOptions);
            resolution.EnsureSuccessStatusCode();
            Assert.Equal(AlertState.Resolved, (await resolution.Content.ReadFromJsonAsync<AlertView>(JsonOptions))!.State);
            resolved = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Resolved", JsonOptions);
            Assert.Equal(2, resolved!.TotalCount);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Time_dependent_candidate_is_rechecked_when_its_threshold_is_due()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-time");
        var dbPath = Path.Combine(root, "alerts.db");
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        try
        {
            using var factory = new AlertsFactory(dbPath, clock);
            using var client = factory.CreateClient();
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var now = clock.GetUtcNow(); var project = new Project { Name = "Timed project" };
                var instance = new JiraInstance { Name = "Timed", SiteUrl = "https://example.atlassian.net", State = JiraConnectionState.Connected, LastSuccessfulSyncAtUtc = now };
                var jiraProject = new JiraProject { JiraInstance = instance, ExternalProjectId = "200", ProjectKey = "TIME", Name = "Timed" };
                var issue = new JiraIssue { JiraInstance = instance, JiraProject = jiraProject, ExternalIssueId = "2001", IssueKey = "TIME-1",
                    Summary = "Not overdue yet", StatusName = "Open", JiraUpdatedAtUtc = now.AddMinutes(-30), SyncedAtUtc = now, LastObservedAtUtc = now };
                jiraProject.LocalProjectLinks.Add(new ProjectJiraProject { Project = project });
                db.AddRange(project, instance, jiraProject, issue); await db.SaveChangesAsync();
            }
            var rules = await client.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", JsonOptions);
            var rule = rules!.Single(x => x.Code == "jira-inactive");
            var updated = await client.PutAsJsonAsync("/api/alert-rules/jira-inactive", new UpdateAlertRuleInput(true, rule.Severity, 60,
                0, rule.ParametersJson, "test", "time-threshold-key"), JsonOptions);
            updated.EnsureSuccessStatusCode();

            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            Assert.Equal(0, (await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Active", JsonOptions))!.TotalCount);
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var condition = await db.AlertConditionIdentities.SingleAsync(x => x.AlertRule!.Code == "jira-inactive");
                Assert.NotNull(condition.NextEvaluationAtUtc);
            }

            clock.Advance(TimeSpan.FromMinutes(31));
            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=false", null);
            var active = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Active", JsonOptions);
            Assert.Equal(1, active!.TotalCount);
            var alert = Assert.Single(active.Items);
            Assert.EndsWith(":2001", alert.SourceKey, StringComparison.Ordinal);
            var suppress = new SuppressAlertInput("reviewer", "Short maintenance window", clock.GetUtcNow().AddMinutes(5), "expiring-suppression");
            var response = await client.PostAsJsonAsync($"/api/alerts/{alert.Id}/suppression", suppress, JsonOptions);
            response.EnsureSuccessStatusCode();
            Assert.True((await response.Content.ReadFromJsonAsync<AlertView>(JsonOptions))!.IsSuppressed);
            clock.Advance(TimeSpan.FromMinutes(6));
            await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            var recovered = await client.GetFromJsonAsync<AlertView>($"/api/alerts/{alert.Id}", JsonOptions);
            Assert.False(recovered!.IsSuppressed);
            Assert.Contains(recovered.Events, e => e.Kind == AlertEventKind.SuppressionExpired);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Active_release_without_explicit_rollout_policy_does_not_create_pending_alert()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-no-rollout");
        try
        {
            using var factory = new AlertsFactory(Path.Combine(root, "alerts.db"));
            using var client = factory.CreateClient();
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var project = new Project { Name = "Unscheduled release" };
                var component = new ProjectComponent { Project = project, Name = "API", Kind = ProjectComponentKind.Api };
                var release = new Release { Project = project, Name = "1.0", Status = ReleaseStatus.Active,
                    CreationIdempotencyKey = "release-test", CreationPayloadHash = new string('A', 64) };
                release.Components.Add(new ReleaseComponent { ProjectComponent = component, ComponentNameSnapshot = "API", ComponentKindSnapshot = ProjectComponentKind.Api });
                db.AddRange(project, component, release);
                await db.SaveChangesAsync();
            }
            (await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null)).EnsureSuccessStatusCode();
            var pending = await client.GetFromJsonAsync<AlertPage>("/api/alerts?ruleCode=release-partial", JsonOptions);
            Assert.Equal(0, pending!.TotalCount);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Historical_failed_check_is_not_alerted_when_latest_check_is_successful()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-ci-current");
        try
        {
            using var factory = new AlertsFactory(Path.Combine(root, "alerts.db"));
            using var client = factory.CreateClient();
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var now = DateTimeOffset.UtcNow;
                var project = new Project { Name = "CI freshness" };
                var repository = new Repository { Project = project, Path = Path.Combine(root, "repo") };
                var installation = new GitHubInstallation { Name = "Local app", State = GitHubConnectionState.Connected, LastSuccessfulSyncAtUtc = now };
                var remote = new GitHubRepository { GitHubId = 788, Installation = installation, OwnerLogin = "local", Name = "repo", FullName = "local/repo", IsPrivate = true, SyncedAtUtc = now };
                var sha = new string('a', 40);
                remote.LocalLinks.Add(new RepositoryGitHubLink { Repository = repository, IsManuallyConfirmed = true, LinkedAtUtc = now });
                remote.Items.Add(new GitHubItem { Id = 8801, Kind = GitHubItemKind.CheckRun, ExternalKey = "run-old", Title = "build", State = "failure", Sha = sha, RemoteUpdatedAtUtc = now.AddMinutes(-20), SyncedAtUtc = now });
                remote.Items.Add(new GitHubItem { Id = 8802, Kind = GitHubItemKind.CheckRun, ExternalKey = "run-new", Title = "build", State = "success", Sha = sha, RemoteUpdatedAtUtc = now.AddMinutes(-5), SyncedAtUtc = now });
                db.AddRange(project, repository, installation, remote); await db.SaveChangesAsync();
            }
            (await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null)).EnsureSuccessStatusCode();
            var ciAlerts = await client.GetFromJsonAsync<AlertPage>("/api/alerts?ruleCode=ci-failed", JsonOptions);
            Assert.Equal(0, ciAlerts!.TotalCount);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Alert_events_and_rule_revisions_are_append_only_in_sqlite()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-append-only");
        try
        {
            using var factory = new AlertsFactory(Path.Combine(root, "alerts.db"));
            using var client = factory.CreateClient();
            var rules = await client.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", JsonOptions);
            var ruleId = rules!.Single(x => x.Code == "ci-failed").Id;
            Guid eventId; Guid revisionId;
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var identity = new AlertConditionIdentity { AlertRuleId = ruleId, SourceKind = AlertSourceKind.GitHubCheck,
                    SourceKey = "synthetic", ScopeKey = "test", DeduplicationKey = Guid.NewGuid().ToString("N") };
                var alert = new Alert { ConditionIdentity = identity, State = AlertState.Resolved, Severity = AlertSeverity.Medium,
                    RuleRevision = 1, Title = "Synthetic", Description = "Synthetic", ResolutionReason = "test" };
                var historyEvent = new AlertEvent { Alert = alert, Kind = AlertEventKind.Triggered, EventKey = "synthetic-event",
                    PayloadHash = new string('A', 64), Actor = "test" };
                db.AddRange(identity, alert, historyEvent);
                await db.SaveChangesAsync(); eventId = historyEvent.Id;
                revisionId = await db.AlertRuleRevisions.Where(x => x.AlertRuleId == ruleId).Select(x => x.Id).SingleAsync();
            }

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var historyEvent = await db.AlertEvents.SingleAsync(x => x.Id == eventId);
                historyEvent.Reason = "tampered";
                await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            }
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var revision = await db.AlertRuleRevisions.SingleAsync(x => x.Id == revisionId);
                revision.ParametersJson = "{\"tampered\":true}";
                await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            }
            var invalid = await client.GetAsync("/api/alerts?state=999&pageSize=5000");
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Alert_list_performance_scales_with_sqlite_pagination()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-performance");
        try
        {
            using var factory = new AlertsFactory(Path.Combine(root, "alerts.db"));
            using var client = factory.CreateClient();
            var rules = await client.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", JsonOptions);
            var ruleId = rules!.Single(x => x.Code == "ci-failed").Id;
            var process = System.Diagnostics.Process.GetCurrentProcess();
            long seed = 0;
            foreach (var size in new[] { 1_000, 10_000, 100_000 })
            {
                var batch = size - (int)seed;
                await using (var scope = factory.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        WITH RECURSIVE seq(n) AS (VALUES (1) UNION ALL SELECT n + 1 FROM seq WHERE n < {batch})
                        INSERT INTO AlertConditionIdentities
                            (Id, AlertRuleId, ProjectId, SourceKind, SourceKey, ScopeKey, DeduplicationKey,
                             IsSuppressedUntilClear, SuppressionUntilUtc, NextEvaluationAtUtc, UpdatedAtUtc)
                        SELECT printf('b%07x-0000-0000-0000-%012x', n + {seed}, n + {seed}), {ruleId}, NULL, 8,
                               printf('perf-%d', n + {seed}), 'perf', printf('perf-key-%d', n + {seed}),
                               0, NULL, NULL, strftime('%Y-%m-%dT%H:%M:%f+00:00','now') FROM seq;

                        WITH RECURSIVE seq(n) AS (VALUES (1) UNION ALL SELECT n + 1 FROM seq WHERE n < {batch})
                        INSERT INTO Alerts
                            (Id, ConditionIdentityId, Occurrence, State, Severity, RuleRevision, Title, Description,
                             FirstDetectedAtUtc, LastDetectedAtUtc, AcknowledgedAtUtc, AcknowledgedBy, ResolvedAtUtc, ResolutionReason)
                        SELECT printf('a%07x-0000-0000-0000-%012x', n + {seed}, n + {seed}),
                               printf('b%07x-0000-0000-0000-%012x', n + {seed}, n + {seed}),
                               1, 2, 1, 1, 'Synthetic alert', 'Performance certification row',
                               strftime('%Y-%m-%dT%H:%M:%f+00:00','now', printf('-%d seconds', n + {seed})),
                               strftime('%Y-%m-%dT%H:%M:%f+00:00','now', printf('-%d seconds', n + {seed})),
                               NULL, NULL, strftime('%Y-%m-%dT%H:%M:%f+00:00','now'), 'synthetic' FROM seq;
                        """);
                }
                seed = size;
                var latencies = new List<double>();
                var memoryBefore = GC.GetTotalMemory(forceFullCollection: false);
                for (var sample = 0; sample < 7; sample++)
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var result = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Resolved&page=1&pageSize=50", JsonOptions);
                    timer.Stop();
                    Assert.Equal(size, result!.TotalCount);
                    Assert.Equal(50, result.Items.Count);
                    Assert.True(result.Items.Zip(result.Items.Skip(1), (left, right) => left.LastDetectedAtUtc >= right.LastDetectedAtUtc).All(x => x));
                    latencies.Add(timer.Elapsed.TotalMilliseconds);
                }
                latencies.Sort();
                var p50 = latencies[3]; var p95 = latencies[6];
                var managedHeapDeltaMb = (GC.GetTotalMemory(forceFullCollection: false) - memoryBefore) / 1024d / 1024d;
                output.WriteLine($"alerts={size}; p50_ms={p50:F2}; p95_ms={p95:F2}; process_working_set_mb={process.WorkingSet64 / 1024d / 1024d:F2}; managed_heap_delta_mb={managedHeapDeltaMb:F2}; rows_loaded_per_page=50; rows_counted_in_sqlite={size}");
                var filtered = await client.GetFromJsonAsync<AlertPage>("/api/alerts?ruleCode=ci-failed&fromUtc=2020-01-01T00:00:00Z&toUtc=2099-01-01T00:00:00Z&page=2&pageSize=25", JsonOptions);
                Assert.Equal(size, filtered!.TotalCount);
                Assert.Equal(25, filtered.Items.Count);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Cached_pull_request_current_sha_failure_stale_checkpoint_and_offline_connectors_trigger_locally()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-local-caches");
        var now = DateTimeOffset.UtcNow;
        try
        {
            using var factory = new AlertsFactory(Path.Combine(root, "alerts.db"));
            using var client = factory.CreateClient();
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var project = new Project { Name = "Synthetic alert project" };
                var localRepository = new Repository { Project = project, Path = Path.Combine(root, "repo") };
                var connected = new GitHubInstallation { Name = "Synthetic connected", AppId = 1, InstallationId = 1, State = GitHubConnectionState.Connected, LastSuccessfulSyncAtUtc = now };
                var ghRepo = new GitHubRepository { GitHubId = 987654, Installation = connected, OwnerLogin = "synthetic", Name = "repo", FullName = "synthetic/repo", IsPrivate = true, IsMonitored = true, LastSuccessfulSyncAtUtc = now, SyncedAtUtc = now };
                ghRepo.LocalLinks.Add(new RepositoryGitHubLink { Repository = localRepository, IsManuallyConfirmed = true, LinkedAtUtc = now });
                ghRepo.Items.Add(new GitHubItem { Id = 99001, Kind = GitHubItemKind.PullRequest, ExternalKey = "#41", Title = "Old open PR", State = "open", RemoteUpdatedAtUtc = now.AddDays(-8), SyncedAtUtc = now });
                ghRepo.Items.Add(new GitHubItem { Id = 99002, Kind = GitHubItemKind.CheckRun, ExternalKey = "check-41", Title = "build", State = "failure", Sha = new string('b', 40), RemoteUpdatedAtUtc = now.AddMinutes(-2), SyncedAtUtc = now });
                var offline = new GitHubInstallation { Name = "Synthetic offline", AppId = 2, InstallationId = 2, State = GitHubConnectionState.Offline, LastSuccessfulSyncAtUtc = now.AddDays(-2), LastError = "credential=synthetic-secret" };
                var stale = new GitHubInstallation { Name = "Synthetic stale cache", AppId = 3, InstallationId = 3, State = GitHubConnectionState.Connected, LastSuccessfulSyncAtUtc = now.AddDays(-2) };
                var staleRepo = new GitHubRepository { GitHubId = 987655, Installation = stale, OwnerLogin = "synthetic", Name = "old-cache", FullName = "synthetic/old-cache", IsPrivate = true, SyncedAtUtc = now.AddDays(-2) };
                var session = new WorkSession { Project = project, ProjectNameSnapshot = project.Name, Title = "Old Codex session", StartedAtUtc = now.AddDays(-12), UpdatedAtUtc = now.AddDays(-10) };
                var checkpoint = new Checkpoint { WorkSession = session, Sequence = 1, IdempotencyKey = "synthetic-checkpoint" };
                checkpoint.Revisions.Add(new CheckpointRevision { Checkpoint = checkpoint, Revision = 1, Title = "Old checkpoint", Summary = "Synthetic stale context", ContentMarkdown = "Local synthetic data", PayloadHash = new string('C', 64), CreatedAtUtc = now.AddDays(-10) });
                db.AddRange(project, localRepository, connected, ghRepo, offline, stale, staleRepo, session, checkpoint);
                await db.SaveChangesAsync();
            }

            var evaluation = await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            evaluation.EnsureSuccessStatusCode();
            var page = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Active&page=1&pageSize=100", JsonOptions);
            Assert.Contains(page!.Items, x => x.RuleCode == "pr-inactive" && x.SourceKey.Contains("#41", StringComparison.Ordinal));
            Assert.Contains(page.Items, x => x.RuleCode == "ci-failed" && x.ScopeKey.Contains(new string('b', 40), StringComparison.Ordinal));
            Assert.Contains(page.Items, x => x.RuleCode == "checkpoint-stale");
            Assert.Contains(page.Items, x => x.RuleCode == "connector-stale");
            var coverageJson = await client.GetStringAsync("/api/dashboard/projects");
            Assert.DoesNotContain("synthetic-secret", coverageJson, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Explicit_rollout_and_exact_sql_revision_alerts_are_evaluated_without_inference()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-alerts-release-sql");
        var dbPath = Path.Combine(root, "alerts.db");
        var now = DateTimeOffset.UtcNow;
        try
        {
            using var factory = new AlertsFactory(dbPath);
            using var client = factory.CreateClient();
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var project = new Project { Name = "Synthetic delivery project" };
                var qa = new EnvironmentConfiguration { Project = project, Name = "QA", Code = "QA", SortOrder = 1 };
                var uat = new EnvironmentConfiguration { Project = project, Name = "UAT", Code = "UAT", SortOrder = 2 };
                var components = Enumerable.Range(1, 3).Select(i => new ProjectComponent { Project = project, Name = $"Component {i}", Kind = ProjectComponentKind.Api }).ToArray();
                var release = new Release { Project = project, Name = "1.0-cert", Status = ReleaseStatus.Active, CreationIdempotencyKey = "synthetic-release", CreationPayloadHash = new string('D', 64) };
                var previousRelease = new Release { Project = project, Name = "0.9-cert", Status = ReleaseStatus.Active, CreationIdempotencyKey = "synthetic-previous-release", CreationPayloadHash = new string('6', 64) };
                var inclusions = components.Select(c => new ReleaseComponent { Release = release, ProjectComponent = c, ComponentNameSnapshot = c.Name, ComponentKindSnapshot = c.Kind }).ToArray();
                var policy = new ReleaseRolloutPolicy { Release = release, Environment = qa, TargetAtUtc = now.AddDays(-2), GracePeriodMinutes = 0, IsActive = true };
                foreach (var inclusion in inclusions) policy.RequiredComponents.Add(new ReleaseRolloutComponent { ReleaseComponent = inclusion });

                var failed = new DeploymentAttempt { ReleaseComponent = inclusions[0], Environment = qa, ReleaseNameSnapshot = release.Name, ComponentNameSnapshot = inclusions[0].ComponentNameSnapshot,
                    EnvironmentNameSnapshot = qa.Name, CreationIdempotencyKey = "synthetic-failed", CreationPayloadHash = new string('E', 64), ResponsiblePerson = "synthetic", DeclaredStatus = DeploymentDeclaredStatus.Failed, CreatedAtUtc = now.AddDays(-1), EndedAtUtc = now.AddDays(-1) };
                var unverified = new DeploymentAttempt { ReleaseComponent = inclusions[1], Environment = qa, ReleaseNameSnapshot = release.Name, ComponentNameSnapshot = inclusions[1].ComponentNameSnapshot,
                    EnvironmentNameSnapshot = qa.Name, CreationIdempotencyKey = "synthetic-unverified", CreationPayloadHash = new string('F', 64), ResponsiblePerson = "synthetic", DeclaredStatus = DeploymentDeclaredStatus.Succeeded, ArtifactVersion = "qa-1", CreatedAtUtc = now.AddDays(-2), EndedAtUtc = now.AddDays(-2) };
                var differentUat = new DeploymentAttempt { ReleaseComponent = inclusions[1], Environment = uat, ReleaseNameSnapshot = release.Name, ComponentNameSnapshot = inclusions[1].ComponentNameSnapshot,
                    EnvironmentNameSnapshot = uat.Name, CreationIdempotencyKey = "synthetic-uat", CreationPayloadHash = new string('1', 64), ResponsiblePerson = "synthetic", DeclaredStatus = DeploymentDeclaredStatus.Succeeded, ArtifactVersion = "uat-1", CreatedAtUtc = now.AddDays(-1), EndedAtUtc = now.AddDays(-1) };
                var scripts = new[] { "pending", "failed", "skipped" }.Select((key, index) => new SqlScript { Project = project, ProjectComponent = components[2], ScriptKey = $"synthetic-{key}", Name = $"{key}.sql", CreationIdempotencyKey = $"create-{key}", CreationPayloadHash = new string((char)('A' + index), 64) }).ToArray();
                var revisions = scripts.Select((script, index) => new SqlScriptRevision { SqlScript = script, Sha256 = new string((char)('a' + index), 64), ByteLength = 4, EncodingName = "utf-8", SourcePathSnapshot = $"sql/{script.Name}" }).ToArray();
                var pendingRevision = new SqlScriptRevision { SqlScript = scripts[0], Sha256 = new string('f', 64), ByteLength = 5, EncodingName = "utf-8", SourcePathSnapshot = "sql/pending.sql" };
                var previousInclusion = new ReleaseSqlScript { Release = previousRelease, SqlScript = scripts[0], SqlScriptRevision = revisions[0], ProjectComponent = components[2],
                    ScriptNameSnapshot = scripts[0].Name, SourcePathSnapshot = "sql/pending.sql", Sha256Snapshot = revisions[0].Sha256, Order = 1,
                    CreationIdempotencyKey = "include-previous", CreationPayloadHash = new string('7', 64) };
                var inclusionsSql = scripts.Select((script, index) => new ReleaseSqlScript { Release = release, SqlScript = script, SqlScriptRevision = index == 0 ? pendingRevision : revisions[index], ProjectComponent = components[2],
                    ScriptNameSnapshot = script.Name, SourcePathSnapshot = $"sql/{script.Name}", Sha256Snapshot = index == 0 ? pendingRevision.Sha256 : revisions[index].Sha256, Order = index + 1,
                    CreationIdempotencyKey = $"include-{index}", CreationPayloadHash = new string((char)('1' + index), 64) }).ToArray();
                var previousSuccess = new SqlScriptExecution { ReleaseSqlScript = previousInclusion, Environment = qa, IdempotencyKey = "exec-previous-success", PayloadHash = new string('8', 64), Actor = "synthetic", Sequence = 1, CapturedAtUtc = now.AddDays(-1) };
                previousSuccess.Events.Add(new SqlScriptExecutionEvent { SqlScriptExecution = previousSuccess, IdempotencyKey = "event-previous-success", PayloadHash = new string('9', 64), State = SqlScriptExecutionState.Succeeded, Actor = "synthetic", Sequence = 1, DeclaredAtUtc = now.AddDays(-1), CapturedAtUtc = now.AddDays(-1) });
                var failedExecution = new SqlScriptExecution { ReleaseSqlScript = inclusionsSql[1], Environment = qa, IdempotencyKey = "exec-failed", PayloadHash = new string('2', 64), Actor = "synthetic", Sequence = 1, CapturedAtUtc = now.AddDays(-1) };
                failedExecution.Events.Add(new SqlScriptExecutionEvent { SqlScriptExecution = failedExecution, IdempotencyKey = "event-failed", PayloadHash = new string('3', 64), State = SqlScriptExecutionState.Failed, Actor = "synthetic", Sequence = 1, DeclaredAtUtc = now.AddDays(-1), CapturedAtUtc = now.AddDays(-1) });
                var skippedExecution = new SqlScriptExecution { ReleaseSqlScript = inclusionsSql[2], Environment = qa, IdempotencyKey = "exec-skipped", PayloadHash = new string('4', 64), Actor = "synthetic", Sequence = 1, CapturedAtUtc = now.AddDays(-1) };
                skippedExecution.Events.Add(new SqlScriptExecutionEvent { SqlScriptExecution = skippedExecution, IdempotencyKey = "event-skipped", PayloadHash = new string('5', 64), State = SqlScriptExecutionState.Skipped, Actor = "synthetic", Justification = "Not required in QA", Sequence = 1, DeclaredAtUtc = now.AddDays(-1), CapturedAtUtc = now.AddDays(-1) });
                db.AddRange(project, qa, uat); db.ProjectComponents.AddRange(components); db.Releases.AddRange(release, previousRelease); db.ReleaseRolloutPolicies.Add(policy);
                db.DeploymentAttempts.AddRange(failed, unverified, differentUat); db.SqlScripts.AddRange(scripts); db.SqlScriptRevisions.AddRange(revisions);
                db.SqlScriptRevisions.Add(pendingRevision); db.ReleaseSqlScripts.AddRange(inclusionsSql); db.ReleaseSqlScripts.Add(previousInclusion);
                db.SqlScriptExecutions.AddRange(previousSuccess, failedExecution, skippedExecution);
                await db.SaveChangesAsync();
            }
            var evaluate = await client.PostAsync("/api/alerts/evaluate?fullReconciliation=true", null);
            evaluate.EnsureSuccessStatusCode();
            var alerts = await client.GetFromJsonAsync<AlertPage>("/api/alerts?state=Active&pageSize=100", JsonOptions);
            Assert.Contains(alerts!.Items, x => x.RuleCode == "release-partial");
            Assert.Contains(alerts.Items, x => x.RuleCode == "deployment-failed");
            Assert.Contains(alerts.Items, x => x.RuleCode == "deployment-unverified");
            Assert.Contains(alerts.Items, x => x.RuleCode == "sql-pending" && x.Title.Contains("pending.sql", StringComparison.Ordinal));
            Assert.Contains(alerts.Items, x => x.RuleCode == "sql-failed" && x.Title.Contains("failed.sql", StringComparison.Ordinal));
            Assert.DoesNotContain(alerts.Items, x => x.RuleCode.StartsWith("sql-", StringComparison.Ordinal) && x.Title.Contains("skipped.sql", StringComparison.Ordinal));
            Assert.DoesNotContain(alerts.Items, x => x.RuleCode == "environment-mismatch");
            var persistedAlert = alerts.Items.First(x => x.RuleCode == "sql-failed");
            (await client.PostAsJsonAsync($"/api/alerts/{persistedAlert.Id}/acknowledgement", new AcknowledgeAlertInput("certifier", "persist across restart", "persist-ack"), JsonOptions)).EnsureSuccessStatusCode();
            var policyCount = (await client.GetFromJsonAsync<AlertRolloutPolicyView[]>($"/api/alert-rollout-policies?projectId={persistedAlert.ProjectId}", JsonOptions))!.Length;
            Assert.Equal(1, policyCount);
            client.Dispose(); factory.Dispose(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            using var restarted = new AlertsFactory(dbPath);
            using var recoveredClient = restarted.CreateClient();
            var recoveredAlert = await recoveredClient.GetFromJsonAsync<AlertView>($"/api/alerts/{persistedAlert.Id}", JsonOptions);
            Assert.Equal(AlertState.Acknowledged, recoveredAlert!.State);
            Assert.Contains(recoveredAlert.Events, x => x.Kind == AlertEventKind.Triggered);
            Assert.Contains(recoveredAlert.Events, x => x.Kind == AlertEventKind.Acknowledged);
            Assert.Equal(policyCount, (await recoveredClient.GetFromJsonAsync<AlertRolloutPolicyView[]>($"/api/alert-rollout-policies?projectId={persistedAlert.ProjectId}", JsonOptions))!.Length);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class AlertsFactory(string dbPath, TimeProvider? timeProvider = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            TestingSqliteDatabase.ConfigureHost(builder, dbPath);
            if (timeProvider is not null) builder.ConfigureTestServices(services => { services.RemoveAll<TimeProvider>(); services.AddSingleton(timeProvider); });
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }
}
