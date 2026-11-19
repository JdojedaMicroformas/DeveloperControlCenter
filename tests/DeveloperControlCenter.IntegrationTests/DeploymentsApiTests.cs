using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class DeploymentsApiTests
{
    [Fact]
    public async Task ReleaseHistoryIsIdempotentAppendOnlyRecoverableAndShowsUncertaintyAfterFailure()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dcc-deploy-{Guid.NewGuid():N}"); Directory.CreateDirectory(folder);
        var databasePath = Path.Combine(folder, "deployments.db");
        var projectId = Guid.NewGuid(); var componentId = Guid.NewGuid(); var secondComponentId = Guid.NewGuid(); var repoId = Guid.NewGuid();
        var jiraIssueId = Guid.NewGuid(); var githubInstallationId = Guid.NewGuid();
        Guid releaseId; Guid releaseComponentId; Guid environmentId; Guid firstDeploymentId; Guid verifiedId;
        try
        {
            using (var factory = new DeploymentsFactory(databasePath))
            {
                using var client = factory.CreateClient();
                await using (var db = await factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContextAsync())
                {
                    db.Projects.Add(new Project { Id = projectId, Name = "Deployment test project" });
                    db.Repositories.Add(new Repository { Id = repoId, ProjectId = projectId, Path = Path.Combine(folder, "repo") });
                    db.ProjectComponents.AddRange(
                        new ProjectComponent { Id = componentId, ProjectId = projectId, Name = "API", Kind = ProjectComponentKind.Api },
                        new ProjectComponent { Id = secondComponentId, ProjectId = projectId, Name = "Worker", Kind = ProjectComponentKind.Worker });
                    db.JiraInstances.Add(new JiraInstance { Name = "Test Jira", SiteUrl = "https://example.atlassian.net", AuthenticationMode = JiraAuthenticationMode.PersonalApiTokenBasic });
                    db.JiraIssues.Add(new JiraIssue { Id = jiraIssueId, JiraInstanceId = db.JiraInstances.Local.Single().Id, ExternalIssueId = "1001", IssueKey = "DCC-15", Summary = "Deployment test" });
                    db.ProjectJiraIssues.Add(new ProjectJiraIssue { ProjectId = projectId, JiraIssueId = jiraIssueId });
                    db.GitHubInstallations.Add(new GitHubInstallation { Id = githubInstallationId, Name = "Test App", AppId = 1, InstallationId = 2, State = GitHubConnectionState.Connected });
                    db.GitHubRepositories.Add(new GitHubRepository { GitHubId = 123, InstallationId = githubInstallationId, OwnerLogin = "test", Name = "repo", FullName = "test/repo", IsPrivate = true, SyncedAtUtc = DateTimeOffset.UtcNow });
                    db.GitHubItems.Add(new GitHubItem { Id = 321, GitHubRepositoryId = 123, Kind = GitHubItemKind.PullRequest, ExternalKey = "PR-4", Title = "Deploy feature", SyncedAtUtc = DateTimeOffset.UtcNow });
                    db.RepositoryGitHubLinks.Add(new RepositoryGitHubLink { RepositoryId = repoId, GitHubRepositoryId = 123, IsManuallyConfirmed = true, LinkedAtUtc = DateTimeOffset.UtcNow });
                    await db.SaveChangesAsync();
                }

                var env = await client.PostAsJsonAsync("/api/deployments/environments", new { projectId, name = "Test", code = "TEST", sortOrder = 1 }); env.EnsureSuccessStatusCode();
                environmentId = (await env.Content.ReadFromJsonAsync<EnvironmentResponse>())!.Id;
                (await client.PostAsJsonAsync("/api/deployments/environments", new { projectId, name = "Production", code = "PROD", sortOrder = 4 })).EnsureSuccessStatusCode();
                (await client.PutAsJsonAsync($"/api/deployments/components/{componentId}/repositories/{repoId}", new { })).EnsureSuccessStatusCode();

                var releaseResponse = await client.PostAsJsonAsync("/api/deployments/releases", new { projectId, name = "2026.11", description = "Local acceptance", idempotencyKey = "release-create-1" });
                Assert.Equal(HttpStatusCode.Created, releaseResponse.StatusCode); var release = await releaseResponse.Content.ReadFromJsonAsync<ReleaseResponse>(); releaseId = release!.Id;
                var sameRelease = await client.PostAsJsonAsync("/api/deployments/releases", new { projectId, name = "2026.11", description = "Local acceptance", idempotencyKey = "release-create-1" });
                Assert.Equal(HttpStatusCode.Created, sameRelease.StatusCode);
                var releaseConflict = await client.PostAsJsonAsync("/api/deployments/releases", new { projectId, name = "different", description = "Local acceptance", idempotencyKey = "release-create-1" });
                Assert.Equal(HttpStatusCode.Conflict, releaseConflict.StatusCode);

                var component1 = await client.PostAsJsonAsync($"/api/deployments/releases/{releaseId}/components", new { projectComponentId = componentId, sourceCommitSha = new string('a', 40), artifactVersion = "api-1", artifactHashSha256 = new string('1', 64), artifactIdentifier = "registry/api:1" });
                component1.EnsureSuccessStatusCode(); releaseComponentId = (await component1.Content.ReadFromJsonAsync<ReleaseComponentResponse>())!.Id;
                var component2 = await client.PostAsJsonAsync($"/api/deployments/releases/{releaseId}/components", new { projectComponentId = secondComponentId, sourceCommitSha = new string('a', 40), artifactVersion = "worker-1", artifactHashSha256 = new string('2', 64), artifactIdentifier = "registry/worker:1" });
                component2.EnsureSuccessStatusCode();
                var linkOptions = await client.GetFromJsonAsync<LinkOptionsResponse>($"/api/deployments/link-options?projectId={projectId}");
                Assert.Contains(linkOptions!.JiraIssues, x => x.Key == "DCC-15"); Assert.Contains(linkOptions.GitHubItems, x => x.Key == "PR-4");
                (await client.PutAsJsonAsync($"/api/deployments/release-components/{releaseComponentId}/links", new { jiraIssueId, gitHubItemId = (long?)null })).EnsureSuccessStatusCode();
                (await client.PutAsJsonAsync($"/api/deployments/release-components/{releaseComponentId}/links", new { jiraIssueId = (Guid?)null, gitHubItemId = 321L })).EnsureSuccessStatusCode();
                var rename = await client.PutAsJsonAsync($"/api/deployments/components/{componentId}", new { projectId, name = "API renamed", kind = "Api", description = (string?)null }); rename.EnsureSuccessStatusCode();
                var releaseDetails = await client.GetFromJsonAsync<ReleaseResponseWithComponents[]>($"/api/deployments/releases?projectId={projectId}");
                var snapshots = releaseDetails!.Single().Components;
                Assert.Equal("API", snapshots.Single(x => x.ProjectComponentId == componentId).ComponentName);
                Assert.Equal(new string('a', 40), snapshots.Single(x => x.ProjectComponentId == componentId).SourceCommitSha);
                Assert.Equal(new string('a', 40), snapshots.Single(x => x.ProjectComponentId == secondComponentId).SourceCommitSha);
                Assert.NotEqual(snapshots.Single(x => x.ProjectComponentId == componentId).ArtifactHashSha256, snapshots.Single(x => x.ProjectComponentId == secondComponentId).ArtifactHashSha256);
                Assert.Contains("DCC-15", snapshots.Single(x => x.ProjectComponentId == componentId).JiraKeys);
                Assert.Contains("PR-4", snapshots.Single(x => x.ProjectComponentId == componentId).GitHubKeys);
                var activateRelease = await client.PutAsJsonAsync($"/api/deployments/releases/{releaseId}/status", new { status = "Active", actor = "Tester", idempotencyKey = "release-active-1" }); activateRelease.EnsureSuccessStatusCode();
                var sameActivation = await client.PutAsJsonAsync($"/api/deployments/releases/{releaseId}/status", new { status = "Active", actor = "Tester", idempotencyKey = "release-active-1" }); Assert.Equal(HttpStatusCode.NoContent, sameActivation.StatusCode);
                var releaseKeyConflict = await client.PutAsJsonAsync($"/api/deployments/releases/{releaseId}/status", new { status = "Active", actor = "Different actor", idempotencyKey = "release-active-1" }); Assert.Equal(HttpStatusCode.Conflict, releaseKeyConflict.StatusCode);

                var attemptRequest = new { releaseComponentId, environmentId, kind = "Standard", rollbackSourceDeploymentId = (Guid?)null, sourceCommitSha = new string('a', 40), artifactVersion = "api-1", artifactHashSha256 = new string('1', 64), artifactIdentifier = "registry/api:1", responsiblePerson = "Tester", notes = (string?)null, idempotencyKey = "attempt-standard-1" };
                var attemptResponse = await client.PostAsJsonAsync("/api/deployments/attempts", attemptRequest);
                Assert.Equal(HttpStatusCode.Created, attemptResponse.StatusCode); firstDeploymentId = (await attemptResponse.Content.ReadFromJsonAsync<AttemptResponse>())!.Id;
                var attemptRetry = await client.PostAsJsonAsync("/api/deployments/attempts", attemptRequest); attemptRetry.EnsureSuccessStatusCode();
                Assert.Equal(firstDeploymentId, (await attemptRetry.Content.ReadFromJsonAsync<AttemptResponse>())!.Id);
                var attemptKeyConflict = await client.PostAsJsonAsync("/api/deployments/attempts", new { releaseComponentId, environmentId, kind = "Standard", rollbackSourceDeploymentId = (Guid?)null, sourceCommitSha = new string('a', 40), artifactVersion = "api-different", artifactHashSha256 = new string('1', 64), artifactIdentifier = "registry/api:1", responsiblePerson = "Tester", notes = (string?)null, idempotencyKey = "attempt-standard-1" });
                Assert.Equal(HttpStatusCode.Conflict, attemptKeyConflict.StatusCode);
                var startEvent = new { kind = "StatusChanged", declaredStatus = "Started", actor = "Tester", message = "Started", idempotencyKey = "event-start-1" };
                var event1 = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/events", startEvent); event1.EnsureSuccessStatusCode(); var eventId = (await event1.Content.ReadFromJsonAsync<EventResponse>())!.Id;
                var eventRetry = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/events", startEvent); eventRetry.EnsureSuccessStatusCode(); Assert.Equal(eventId, (await eventRetry.Content.ReadFromJsonAsync<EventResponse>())!.Id);
                var eventConflict = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/events", new { kind = "StatusChanged", declaredStatus = "Started", actor = "Tester", message = "changed", idempotencyKey = "event-start-1" });
                Assert.Equal(HttpStatusCode.Conflict, eventConflict.StatusCode);
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/events", new { kind = "StatusChanged", declaredStatus = "Succeeded", actor = "Tester", message = (string?)null, idempotencyKey = "event-success-1" })).EnsureSuccessStatusCode();

                var matrixResponse = await client.GetAsync($"/api/deployments/releases/{releaseId}/matrix"); var matrixBody = await matrixResponse.Content.ReadAsStringAsync();
                Assert.True(matrixResponse.IsSuccessStatusCode, matrixBody);
                var matrix = JsonSerializer.Deserialize<MatrixResponse[]>(matrixBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var unverified = matrix!.Single(x => x.ReleaseComponentId == releaseComponentId && x.EnvironmentId == environmentId);
                Assert.Null(unverified.LastVerifiedVersion); Assert.True(unverified.IsUncertain); Assert.False(unverified.IsDeploymentPending); Assert.True(unverified.IsVerificationPending);
                var missingEvidence = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/verifications", new { kind = "Manual", outcome = "Approved", verifiedBy = "Tester", observedArtifactVersion = "api-1", observedArtifactHashSha256 = (string?)null, observedArtifactIdentifier = (string?)null, notes = (string?)null, evidenceIds = Array.Empty<Guid>(), idempotencyKey = "verify-no-evidence" });
                Assert.Equal(HttpStatusCode.BadRequest, missingEvidence.StatusCode);

                var pathEvidence = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/evidence", new { kind = "RelativeFileReference", label = "Unsafe", value = (string?)null, repositoryId = repoId, relativePath = "../../outside.txt", addedBy = "Tester", idempotencyKey = "evidence-path" });
                Assert.Equal(HttpStatusCode.BadRequest, pathEvidence.StatusCode);
                var evidenceResponse = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/evidence", new { kind = "Text", label = "Manual smoke test", value = "Observed version api-1", repositoryId = (Guid?)null, relativePath = (string?)null, addedBy = "Tester", idempotencyKey = "evidence-manual-1" });
                evidenceResponse.EnsureSuccessStatusCode(); var evidenceId = (await evidenceResponse.Content.ReadFromJsonAsync<EvidenceResponse>())!.Id;
                var mismatchedArtifact = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/verifications", new { kind = "Manual", outcome = "Approved", verifiedBy = "Tester", observedArtifactVersion = "api-0", observedArtifactHashSha256 = new string('1', 64), observedArtifactIdentifier = "registry/api:1", notes = (string?)null, evidenceIds = new[] { evidenceId }, idempotencyKey = "verify-conflicting-artifact" });
                Assert.Equal(HttpStatusCode.BadRequest, mismatchedArtifact.StatusCode);
                var verification = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/verifications", new { kind = "Manual", outcome = "Approved", verifiedBy = "Tester", observedArtifactVersion = "api-1", observedArtifactHashSha256 = new string('1', 64), observedArtifactIdentifier = "registry/api:1", notes = (string?)null, evidenceIds = new[] { evidenceId }, idempotencyKey = "verify-manual-1" });
                verification.EnsureSuccessStatusCode(); var verified = (await verification.Content.ReadFromJsonAsync<VerificationResponse>())!; verifiedId = verified.Id;
                Assert.True(verified.HasSufficientEvidence);
                var declaredAutomation = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/verifications", new { kind = "DeclaredAutomationEvidence", outcome = "Approved", verifiedBy = "Tester", observedArtifactVersion = "api-1", observedArtifactHashSha256 = new string('1', 64), observedArtifactIdentifier = "registry/api:1", notes = "Operator reviewed a CI result; authentication is not independently validated.", evidenceIds = new[] { evidenceId }, idempotencyKey = "verify-declared-ci-1" }); declaredAutomation.EnsureSuccessStatusCode();
                var unauthenticatedClaim = await client.PostAsJsonAsync($"/api/deployments/attempts/{firstDeploymentId}/verifications", new { kind = "AuthenticatedAutomation", outcome = "Approved", verifiedBy = "CI", observedArtifactVersion = "api-1", observedArtifactHashSha256 = new string('1', 64), observedArtifactIdentifier = "registry/api:1", notes = (string?)null, evidenceIds = new[] { evidenceId }, idempotencyKey = "verify-authenticated-ci" });
                Assert.Equal(HttpStatusCode.BadRequest, unauthenticatedClaim.StatusCode);

                var failureResponse = await client.PostAsJsonAsync("/api/deployments/attempts", new { releaseComponentId, environmentId, kind = "Standard", rollbackSourceDeploymentId = (Guid?)null, sourceCommitSha = new string('b', 40), artifactVersion = "api-2", artifactHashSha256 = new string('3', 64), artifactIdentifier = "registry/api:2", responsiblePerson = "Tester", notes = (string?)null, idempotencyKey = "attempt-standard-2" });
                failureResponse.EnsureSuccessStatusCode(); var failedId = (await failureResponse.Content.ReadFromJsonAsync<AttemptResponse>())!.Id;
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{failedId}/events", new { kind = "StatusChanged", declaredStatus = "Started", actor = "Tester", message = (string?)null, idempotencyKey = "event-start-2" })).EnsureSuccessStatusCode();
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{failedId}/events", new { kind = "StatusChanged", declaredStatus = "Failed", actor = "Tester", message = "Failed after prior verification", idempotencyKey = "event-fail-2" })).EnsureSuccessStatusCode();
                matrix = await client.GetFromJsonAsync<MatrixResponse[]>($"/api/deployments/releases/{releaseId}/matrix");
                var uncertain = matrix!.Single(x => x.ReleaseComponentId == releaseComponentId && x.EnvironmentId == environmentId);
                Assert.Equal("api-1", uncertain.LastVerifiedVersion); Assert.True(uncertain.IsUncertain); Assert.True(uncertain.IsDeploymentPending); Assert.Equal("Failed", uncertain.LatestAttemptStatus);

                var rollback = await client.PostAsJsonAsync("/api/deployments/attempts", new { releaseComponentId, environmentId, kind = "Rollback", rollbackSourceDeploymentId = failedId, sourceCommitSha = new string('a', 40), artifactVersion = "api-1", artifactHashSha256 = new string('1', 64), artifactIdentifier = "registry/api:1", responsiblePerson = "Tester", notes = "restore prior artifact", idempotencyKey = "attempt-rollback-1" });
                rollback.EnsureSuccessStatusCode(); var rollbackId = (await rollback.Content.ReadFromJsonAsync<AttemptResponse>())!.Id;
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{rollbackId}/events", new { kind = "StatusChanged", declaredStatus = "Started", actor = "Tester", message = (string?)null, idempotencyKey = "rollback-start" })).EnsureSuccessStatusCode();
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{rollbackId}/events", new { kind = "StatusChanged", declaredStatus = "Failed", actor = "Tester", message = "Rollback failed", idempotencyKey = "rollback-fail" })).EnsureSuccessStatusCode();
                var rollbackSuccess = await client.PostAsJsonAsync("/api/deployments/attempts", new { releaseComponentId, environmentId, kind = "Rollback", rollbackSourceDeploymentId = rollbackId, sourceCommitSha = new string('a', 40), artifactVersion = "api-1", artifactHashSha256 = new string('1', 64), artifactIdentifier = "registry/api:1", responsiblePerson = "Tester", notes = "retry rollback", idempotencyKey = "attempt-rollback-2" });
                rollbackSuccess.EnsureSuccessStatusCode(); var rollbackSuccessId = (await rollbackSuccess.Content.ReadFromJsonAsync<AttemptResponse>())!.Id;
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{rollbackSuccessId}/events", new { kind = "StatusChanged", declaredStatus = "Started", actor = "Tester", message = (string?)null, idempotencyKey = "rollback-start-2" })).EnsureSuccessStatusCode();
                (await client.PostAsJsonAsync($"/api/deployments/attempts/{rollbackSuccessId}/events", new { kind = "StatusChanged", declaredStatus = "Succeeded", actor = "Tester", message = "Rollback success declared", idempotencyKey = "rollback-success-2" })).EnsureSuccessStatusCode();

                var close = await client.PutAsJsonAsync($"/api/deployments/releases/{releaseId}/status", new { status = "Closed", actor = "Tester", idempotencyKey = "release-close-1" }); close.EnsureSuccessStatusCode();
                var lateComponent = await client.PostAsJsonAsync($"/api/deployments/releases/{releaseId}/components", new { projectComponentId = Guid.NewGuid(), sourceCommitSha = (string?)null, artifactVersion = "x", artifactHashSha256 = (string?)null, artifactIdentifier = (string?)null });
                Assert.Equal(HttpStatusCode.Conflict, lateComponent.StatusCode);
                (await client.PutAsJsonAsync($"/api/deployments/environments/{environmentId}/active", new { active = false })).EnsureSuccessStatusCode();
                var preservedMatrix = await client.GetFromJsonAsync<MatrixResponse[]>($"/api/deployments/releases/{releaseId}/matrix");
                Assert.Contains(preservedMatrix!, x => x.EnvironmentId == environmentId && x.LastVerifiedVersion == "api-1");
                var productionId = await GetProductionId(client, projectId);
                var compare = await client.GetAsync($"/api/deployments/compare?leftEnvironmentId={environmentId}&rightEnvironmentId={productionId}");
                Assert.True(compare.IsSuccessStatusCode, await compare.Content.ReadAsStringAsync());
                var comparison = await compare.Content.ReadFromJsonAsync<ComparisonResponse>();
                Assert.Contains(comparison!.Components, x => x.Comparison == "Incomplete");
                var history = await client.GetFromJsonAsync<AttemptResponse[]>($"/api/deployments/releases/{releaseId}/history");
                Assert.Equal(4, history!.Length); Assert.Contains(history, x => x.Kind == "Rollback" && x.DeclaredStatus == "Failed"); Assert.Contains(history, x => x.Kind == "Rollback" && x.DeclaredStatus == "Succeeded");

                await using var db2 = await factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContextAsync();
                var stored = await db2.DeploymentEvents.SingleAsync(x => x.Id == eventId); stored.Message = "tampered";
                await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            using (var restarted = new DeploymentsFactory(databasePath))
            using (var client = restarted.CreateClient())
            {
                var recovered = await client.GetFromJsonAsync<AttemptResponse[]>($"/api/deployments/releases/{releaseId}/history");
                Assert.Equal(4, recovered!.Length);
                Assert.Contains(recovered, x => x.Id == firstDeploymentId && x.Verifications.Any(v => v.Id == verifiedId && v.HasSufficientEvidence));
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private static async Task<Guid> GetProductionId(HttpClient client, Guid projectId)
    {
        var items = await client.GetFromJsonAsync<EnvironmentResponse[]>($"/api/deployments/environments?projectId={projectId}"); return items!.Single(x => x.Code == "PROD").Id;
    }

    private sealed class DeploymentsFactory(string path) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:ControlCenter"] = $"Data Source={path}" }));
        }
    }
    private sealed record EnvironmentResponse(Guid Id, Guid ProjectId, string Name, string Code, int SortOrder, bool IsActive);
    private sealed record ReleaseResponse(Guid Id);
    private sealed record ReleaseComponentResponse(Guid Id);
    private sealed record ReleaseResponseWithComponents(Guid Id, IReadOnlyCollection<ReleaseComponentSnapshotResponse> Components);
    private sealed record ReleaseComponentSnapshotResponse(Guid ProjectComponentId, string ComponentName, string? SourceCommitSha, string? ArtifactHashSha256, IReadOnlyCollection<string> JiraKeys, IReadOnlyCollection<string> GitHubKeys);
    private sealed record AttemptResponse(Guid Id, string Kind, string DeclaredStatus, IReadOnlyCollection<VerificationResponse> Verifications);
    private sealed record EventResponse(Guid Id);
    private sealed record EvidenceResponse(Guid Id);
    private sealed record VerificationResponse(Guid Id, bool HasSufficientEvidence);
    private sealed record MatrixResponse(Guid ReleaseComponentId, Guid EnvironmentId, string? LastVerifiedVersion, bool IsUncertain, bool IsDeploymentPending, bool IsVerificationPending, string? LatestAttemptStatus);
    private sealed record ComparisonResponse(IReadOnlyCollection<ComparisonRow> Components);
    private sealed record ComparisonRow(string ComponentName, string Comparison);
    private sealed record LinkOptionsResponse(IReadOnlyCollection<JiraOptionResponse> JiraIssues, IReadOnlyCollection<GitHubOptionResponse> GitHubItems);
    private sealed record JiraOptionResponse(Guid Id, string Key, string Summary);
    private sealed record GitHubOptionResponse(long Id, string Key, string Kind, string? Title);
}
