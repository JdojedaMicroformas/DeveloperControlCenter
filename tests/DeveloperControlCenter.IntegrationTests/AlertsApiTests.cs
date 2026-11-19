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

namespace DeveloperControlCenter.IntegrationTests;

public sealed class AlertsApiTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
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
