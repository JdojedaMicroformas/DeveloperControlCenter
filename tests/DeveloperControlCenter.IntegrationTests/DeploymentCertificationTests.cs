using System.Net;
using System.Net.Http.Json;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class DeploymentCertificationTests
{
    [Fact]
    public async Task FullReleaseFlowPersistsAndReportsIncompleteEnvironmentComparison()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-inc051-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "certification.sqlite");
        try
        {
            Guid projectId; Guid releaseId; Guid uatId; Guid qaId;
            Guid backendComponentId; Guid frontendComponentId; Guid workerComponentId;
            Guid backendReleaseComponentId; Guid frontendReleaseComponentId; Guid workerReleaseComponentId;
            Guid backendAttemptId; Guid frontendAttemptId; Guid rollbackAttemptId; Guid backendEvidenceId; Guid backendVerificationId;

            using (var app = new CertificationApiFactory(databasePath))
            using (var client = app.CreateClient())
            {
                var projectResponse = await client.PostAsJsonAsync("/api/projects/", new { name = "INC-05.1 Certification Project", description = "Synthetic local certification data." });
                Assert.Equal(HttpStatusCode.Created, projectResponse.StatusCode);
                projectId = (await projectResponse.Content.ReadFromJsonAsync<ProjectResponse>())!.Id;

                uatId = await CreateEnvironment(client, projectId, "UAT", "UAT", 3);
                qaId = await CreateEnvironment(client, projectId, "QA", "QA", 2);
                backendComponentId = await CreateComponent(client, projectId, "Backend", "Backend");
                frontendComponentId = await CreateComponent(client, projectId, "Frontend", "Frontend");
                workerComponentId = await CreateComponent(client, projectId, "Worker", "Worker");

                var releaseResponse = await client.PostAsJsonAsync("/api/deployments/releases", new { projectId, name = "1.4.0", description = "Synthetic certification release", idempotencyKey = "inc051-release-create" });
                Assert.Equal(HttpStatusCode.Created, releaseResponse.StatusCode);
                releaseId = (await releaseResponse.Content.ReadFromJsonAsync<ReleaseResponse>())!.Id;
                backendReleaseComponentId = await IncludeComponent(client, releaseId, backendComponentId, new string('a', 40), "1.4.0-backend", new string('1', 64), "packages/backend:1.4.0");
                frontendReleaseComponentId = await IncludeComponent(client, releaseId, frontendComponentId, new string('b', 40), "1.4.0-frontend", new string('2', 64), "packages/frontend:1.4.0");
                workerReleaseComponentId = await IncludeComponent(client, releaseId, workerComponentId, new string('c', 40), "1.4.0-worker", new string('3', 64), "packages/worker:1.4.0");

                var invalidRepository = await client.PutAsync($"/api/deployments/components/{backendComponentId}/repositories/{Guid.NewGuid()}", null);
                Assert.Equal(HttpStatusCode.NotFound, invalidRepository.StatusCode);
                await SetReleaseStatus(client, releaseId, "Active", "inc051-release-active");

                var backend = await CreateAttempt(client, backendReleaseComponentId, uatId, "Standard", null, new string('a', 40), "1.4.0-backend", new string('1', 64), "packages/backend:1.4.0", "inc051-backend");
                backendAttemptId = backend.Id;
                await AddStatus(client, backendAttemptId, "Started", "inc051-backend-start", "Synthetic start.");
                var repeatedEvent = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/events", new { kind = "StatusChanged", declaredStatus = "Started", actor = "Certification", message = "Synthetic start.", idempotencyKey = "inc051-backend-start" });
                Assert.Equal(HttpStatusCode.Created, repeatedEvent.StatusCode);
                var changedPayload = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/events", new { kind = "StatusChanged", declaredStatus = "Started", actor = "Certification", message = "Different payload.", idempotencyKey = "inc051-backend-start" });
                Assert.Equal(HttpStatusCode.Conflict, changedPayload.StatusCode);
                var invalidState = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/events", new { kind = "StatusChanged", declaredStatus = "DeployingNow", actor = "Certification", message = (string?)null, idempotencyKey = "inc051-invalid-state" });
                Assert.Equal(HttpStatusCode.BadRequest, invalidState.StatusCode);
                await AddStatus(client, backendAttemptId, "Succeeded", "inc051-backend-success", "Synthetic success declaration.");

                var matrixAfterSuccess = await GetMatrix(client, releaseId);
                var backendBeforeVerification = matrixAfterSuccess.Single(x => x.ReleaseComponentId == backendReleaseComponentId && x.EnvironmentId == uatId);
                Assert.Equal("Succeeded", backendBeforeVerification.LatestAttemptStatus);
                Assert.Null(backendBeforeVerification.LastVerifiedVersion);
                Assert.True(backendBeforeVerification.IsVerificationPending);
                Assert.True(backendBeforeVerification.IsUncertain);

                var approvalWithoutEvidence = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/verifications", new
                {
                    kind = "Manual", outcome = "Approved", verifiedBy = "Certification", observedArtifactVersion = "1.4.0-backend",
                    observedArtifactHashSha256 = (string?)null, observedArtifactIdentifier = (string?)null, notes = (string?)null,
                    evidenceIds = Array.Empty<Guid>(), idempotencyKey = "inc051-verify-no-evidence"
                });
                Assert.Equal(HttpStatusCode.BadRequest, approvalWithoutEvidence.StatusCode);

                var pathTraversal = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/evidence", new
                {
                    kind = "RelativeFileReference", label = "Rejected path", value = (string?)null, repositoryId = Guid.NewGuid(),
                    relativePath = "../../outside.txt", addedBy = "Certification", idempotencyKey = "inc051-path-traversal"
                });
                Assert.Equal(HttpStatusCode.BadRequest, pathTraversal.StatusCode);

                var evidenceResponse = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/evidence", new
                {
                    kind = "Text", label = "Synthetic manual check", value = "Observed artifact version 1.4.0-backend in the isolated test scenario.",
                    repositoryId = (Guid?)null, relativePath = (string?)null, addedBy = "Certification", idempotencyKey = "inc051-backend-evidence"
                });
                Assert.Equal(HttpStatusCode.Created, evidenceResponse.StatusCode);
                backendEvidenceId = (await evidenceResponse.Content.ReadFromJsonAsync<EvidenceResponse>())!.Id;

                var authenticatedAutomation = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/verifications", new
                {
                    kind = "AuthenticatedAutomation", outcome = "Approved", verifiedBy = "Synthetic CI", observedArtifactVersion = "1.4.0-backend",
                    observedArtifactHashSha256 = (string?)null, observedArtifactIdentifier = (string?)null, notes = "No automation identity provider is configured.",
                    evidenceIds = new[] { backendEvidenceId }, idempotencyKey = "inc051-authenticated-automation"
                });
                Assert.Equal(HttpStatusCode.BadRequest, authenticatedAutomation.StatusCode);

                var verificationResponse = await client.PostAsJsonAsync($"/api/deployments/attempts/{backendAttemptId}/verifications", new
                {
                    kind = "Manual", outcome = "Approved", verifiedBy = "Certification", observedArtifactVersion = "1.4.0-backend",
                    observedArtifactHashSha256 = new string('1', 64), observedArtifactIdentifier = "packages/backend:1.4.0", notes = "Synthetic approval.",
                    evidenceIds = new[] { backendEvidenceId }, idempotencyKey = "inc051-backend-verification"
                });
                Assert.Equal(HttpStatusCode.Created, verificationResponse.StatusCode);
                backendVerificationId = (await verificationResponse.Content.ReadFromJsonAsync<VerificationResponse>())!.Id;

                var frontend = await CreateAttempt(client, frontendReleaseComponentId, uatId, "Standard", null, new string('b', 40), "1.4.0-frontend", new string('2', 64), "packages/frontend:1.4.0", "inc051-frontend");
                frontendAttemptId = frontend.Id;
                await AddStatus(client, frontendAttemptId, "Started", "inc051-frontend-start", "Synthetic start.");
                await AddStatus(client, frontendAttemptId, "Failed", "inc051-frontend-fail", "Synthetic failure.");

                var rollbackResponse = await CreateAttempt(client, backendReleaseComponentId, uatId, "Rollback", backendAttemptId, new string('a', 40), "1.3.9-backend", new string('9', 64), "packages/backend:1.3.9", "inc051-backend-rollback");
                rollbackAttemptId = rollbackResponse.Id;

                var matrix = await GetMatrix(client, releaseId);
                var uatRows = matrix.Where(x => x.EnvironmentId == uatId).ToArray();
                Assert.Equal(3, uatRows.Length);
                var backendRow = uatRows.Single(x => x.ReleaseComponentId == backendReleaseComponentId);
                Assert.Equal(rollbackAttemptId, backendRow.LatestAttemptId);
                Assert.Equal("Planned", backendRow.LatestAttemptStatus);
                Assert.Equal("1.4.0-backend", backendRow.LastSuccessfulDeclaredVersion);
                Assert.Equal("1.4.0-backend", backendRow.LastVerifiedVersion);
                Assert.True(backendRow.IsUncertain);
                Assert.True(backendRow.IsDeploymentPending);
                var frontendRow = uatRows.Single(x => x.ReleaseComponentId == frontendReleaseComponentId);
                Assert.Equal("Failed", frontendRow.LatestAttemptStatus);
                Assert.Null(frontendRow.LastSuccessfulDeclaredVersion);
                Assert.True(frontendRow.IsDeploymentPending);
                var workerRow = uatRows.Single(x => x.ReleaseComponentId == workerReleaseComponentId);
                Assert.Null(workerRow.LatestAttemptId);
                Assert.True(workerRow.IsDeploymentPending);
                Assert.False(workerRow.IsUncertain);

                var historyResponse = await client.GetAsync($"/api/deployments/releases/{releaseId}/history");
                Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
                var history = (await historyResponse.Content.ReadFromJsonAsync<AttemptResponse[]>())!;
                Assert.Equal(3, history.Length);
                Assert.Contains(history, x => x.Id == backendAttemptId && x.DeclaredStatus == "Succeeded" && x.Verifications.Any(v => v.Id == backendVerificationId));
                Assert.Contains(history, x => x.Id == frontendAttemptId && x.DeclaredStatus == "Failed");
                Assert.Contains(history, x => x.Id == rollbackAttemptId && x.Kind == "Rollback" && x.RollbackSourceDeploymentId == backendAttemptId);

                await SetReleaseStatus(client, releaseId, "Closed", "inc051-release-close");
                var closedReleaseMutation = await client.PostAsJsonAsync($"/api/deployments/releases/{releaseId}/components", new
                {
                    projectComponentId = backendComponentId, sourceCommitSha = new string('d', 40), artifactVersion = "1.4.0-late",
                    artifactHashSha256 = new string('d', 64), artifactIdentifier = "packages/backend:late"
                });
                Assert.Equal(HttpStatusCode.Conflict, closedReleaseMutation.StatusCode);
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            using (var restartedApp = new CertificationApiFactory(databasePath))
            using (var restartedClient = restartedApp.CreateClient())
            {
                var releases = await restartedClient.GetFromJsonAsync<ReleaseResponse[]>($"/api/deployments/releases?projectId={projectId}");
                Assert.Contains(releases!, x => x.Id == releaseId && x.Status == "Closed");
                var recoveredHistory = await restartedClient.GetFromJsonAsync<AttemptResponse[]>($"/api/deployments/releases/{releaseId}/history");
                Assert.Equal(3, recoveredHistory!.Length);
                Assert.Contains(recoveredHistory, x => x.Id == backendAttemptId && x.Verifications.Any(v => v.Id == backendVerificationId && v.HasSufficientEvidence));
                Assert.Contains(recoveredHistory, x => x.Id == rollbackAttemptId && x.RollbackSourceDeploymentId == backendAttemptId);
                var recoveredMatrix = await GetMatrix(restartedClient, releaseId);
                Assert.Equal("Planned", recoveredMatrix.Single(x => x.ReleaseComponentId == backendReleaseComponentId && x.EnvironmentId == uatId).LatestAttemptStatus);
                Assert.Equal("Failed", recoveredMatrix.Single(x => x.ReleaseComponentId == frontendReleaseComponentId && x.EnvironmentId == uatId).LatestAttemptStatus);
                Assert.True(recoveredMatrix.Single(x => x.ReleaseComponentId == workerReleaseComponentId && x.EnvironmentId == uatId).IsDeploymentPending);

                var comparisonResponse = await restartedClient.GetAsync($"/api/deployments/compare?leftEnvironmentId={uatId}&rightEnvironmentId={qaId}");
                Assert.Equal(HttpStatusCode.OK, comparisonResponse.StatusCode);
                var comparison = (await comparisonResponse.Content.ReadFromJsonAsync<ComparisonResponse>())!;
                Assert.Equal(3, comparison.Components.Count);
                Assert.Contains(comparison.Components, x => x.Comparison == "Incomplete" && x.ComponentName == "Backend");
                Assert.Contains(comparison.Components, x => x.Comparison == "Incomplete" && x.ComponentName == "Frontend");
                Assert.Contains(comparison.Components, x => x.Comparison == "No data" && x.ComponentName == "Worker");
            }

        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static async Task<Guid> CreateEnvironment(HttpClient client, Guid projectId, string name, string code, int sortOrder)
    {
        var response = await client.PostAsJsonAsync("/api/deployments/environments", new { projectId, name, code, sortOrder });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); return (await response.Content.ReadFromJsonAsync<EnvironmentResponse>())!.Id;
    }

    private static async Task<Guid> CreateComponent(HttpClient client, Guid projectId, string name, string kind)
    {
        var response = await client.PostAsJsonAsync("/api/deployments/components", new { projectId, name, kind, description = $"Synthetic {kind} component." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); return (await response.Content.ReadFromJsonAsync<ComponentResponse>())!.Id;
    }

    private static async Task<Guid> IncludeComponent(HttpClient client, Guid releaseId, Guid componentId, string sha, string version, string hash, string identifier)
    {
        var response = await client.PostAsJsonAsync($"/api/deployments/releases/{releaseId}/components", new
        { projectComponentId = componentId, sourceCommitSha = sha, artifactVersion = version, artifactHashSha256 = hash, artifactIdentifier = identifier });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); return (await response.Content.ReadFromJsonAsync<ReleaseComponentResponse>())!.Id;
    }

    private static async Task SetReleaseStatus(HttpClient client, Guid releaseId, string status, string key)
    {
        var response = await client.PutAsJsonAsync($"/api/deployments/releases/{releaseId}/status", new { status, actor = "Certification", idempotencyKey = key });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task AddStatus(HttpClient client, Guid attemptId, string status, string key, string message)
    {
        var response = await client.PostAsJsonAsync($"/api/deployments/attempts/{attemptId}/events", new
        { kind = "StatusChanged", declaredStatus = status, actor = "Certification", message, idempotencyKey = key });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<AttemptResponse> CreateAttempt(HttpClient client, Guid releaseComponentId, Guid environmentId, string kind,
        Guid? rollbackSource, string sourceSha, string version, string hash, string identifier, string key)
    {
        var response = await client.PostAsJsonAsync("/api/deployments/attempts", new
        {
            releaseComponentId, environmentId, kind, rollbackSourceDeploymentId = rollbackSource, sourceCommitSha = sourceSha,
            artifactVersion = version, artifactHashSha256 = hash, artifactIdentifier = identifier,
            responsiblePerson = "Certification", notes = "Synthetic local certification attempt.", idempotencyKey = key
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); return (await response.Content.ReadFromJsonAsync<AttemptResponse>())!;
    }

    private static async Task<MatrixResponse[]> GetMatrix(HttpClient client, Guid releaseId)
    {
        var response = await client.GetAsync($"/api/deployments/releases/{releaseId}/matrix");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MatrixResponse[]>())!;
    }

    private sealed class CertificationApiFactory(string databasePath) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:ControlCenter"] = $"Data Source={databasePath}" }));
        }
    }

    private sealed record ProjectResponse(Guid Id);
    private sealed record EnvironmentResponse(Guid Id);
    private sealed record ComponentResponse(Guid Id);
    private sealed record ReleaseResponse(Guid Id, string Status);
    private sealed record ReleaseComponentResponse(Guid Id);
    private sealed record AttemptResponse(Guid Id, string Kind, Guid? RollbackSourceDeploymentId, string DeclaredStatus, IReadOnlyCollection<VerificationResponse> Verifications);
    private sealed record EvidenceResponse(Guid Id);
    private sealed record VerificationResponse(Guid Id, bool HasSufficientEvidence);
    private sealed record MatrixResponse(Guid ReleaseComponentId, string ComponentName, Guid EnvironmentId, Guid? LatestAttemptId,
        string? LatestAttemptStatus, string? LastSuccessfulDeclaredVersion, string? LastVerifiedVersion,
        bool IsDeploymentPending, bool IsVerificationPending, bool IsUncertain);
    private sealed record ComparisonResponse(IReadOnlyCollection<ComparisonRow> Components);
    private sealed record ComparisonRow(string ComponentName, string Comparison);
}
