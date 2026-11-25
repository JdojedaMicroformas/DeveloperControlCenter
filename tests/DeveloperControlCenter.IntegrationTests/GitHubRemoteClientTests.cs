using System.Net;
using System.Security.Cryptography;
using System.Text;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.GitHub;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class GitHubRemoteClientTests
{
    [Fact]
    public void AppJwtIsRs256SignedAndExpiresWithinTenMinutes()
    {
        using var rsa = RSA.Create(2048);
        var now = DateTimeOffset.Parse("2026-11-18T12:00:00Z");
        var jwt = GitHubAppJwt.Create(1234, rsa.ExportRSAPrivateKeyPem(), now);
        var parts = jwt.Split('.');
        var signed = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        var signature = DecodeBase64Url(parts[2]);
        Assert.True(rsa.VerifyData(signed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        signature[0] ^= 0x01;
        Assert.False(rsa.VerifyData(signed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using var payload = System.Text.Json.JsonDocument.Parse(DecodeBase64Url(parts[1]));
        Assert.Equal("1234", payload.RootElement.GetProperty("iss").GetString());
        Assert.Equal(now.AddSeconds(-60).ToUnixTimeSeconds(), payload.RootElement.GetProperty("iat").GetInt64());
        Assert.Equal(now.AddMinutes(9).ToUnixTimeSeconds(), payload.RootElement.GetProperty("exp").GetInt64());
    }

    [Fact]
    public async Task ClientPaginatesCachesTokensRenewsBeforeExpiryAndOnlyReadsRepositoryData()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-18T12:00:00Z"));
        var handler = new RecordingHandler(clock);
        var httpFactory = new HandlerFactory(handler);
        var factory = new GitHubRemoteClientFactory(clock, httpFactory);
        var client = factory.Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());

        var repositories = await client.GetInstallationRepositoriesAsync(CancellationToken.None);
        Assert.Equal(2, repositories.Count);
        Assert.Equal("renamed-private", repositories.Single(x => x.Id == 44).Name);
        Assert.True(repositories.Single(x => x.Id == 43).IsPrivate);
        Assert.False(repositories.Single(x => x.Id == 44).IsPrivate);
        Assert.Equal("ghs_simulated", handler.Requests.First(x => x.Method == HttpMethod.Get).Authorization);

        var items = await client.GetRepositoryItemsAsync("octo", "sample", CancellationToken.None);
        Assert.Contains(items, x => x.Kind == GitHubItemKind.PullRequest && x.State == "open");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.PullRequest && x.State == "closed");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.PullRequest && x.State == "merged");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.Review && x.State == "APPROVED");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.CommitStatus && x.State == "pending");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.CommitStatus && x.State == "success");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.CommitStatus && x.State == "failure");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.CheckRun && x.State == "queued");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.CheckRun && x.State == "success");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.CheckRun && x.State == "failure");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.WorkflowRun && x.State == "in_progress");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.WorkflowRun && x.State == "success");
        Assert.Contains(items, x => x.Kind == GitHubItemKind.WorkflowRun && x.State == "failure");
        Assert.All(handler.Requests.Where(x => x.Path.Contains("/repos/")), x => Assert.Equal(HttpMethod.Get, x.Method));
        Assert.Equal(1, handler.Requests.Count(x => x.Method == HttpMethod.Post));

        clock.Advance(TimeSpan.FromMinutes(6));
        _ = await client.GetInstallationRepositoriesAsync(CancellationToken.None);
        Assert.Equal(2, handler.Requests.Count(x => x.Method == HttpMethod.Post));
        clock.Advance(TimeSpan.FromMinutes(10));
        _ = await client.GetInstallationRepositoriesAsync(CancellationToken.None);
        Assert.Equal(3, handler.Requests.Count(x => x.Method == HttpMethod.Post));
    }

    [Fact]
    public void InvalidPrivateKeyIsRejectedBeforeMakingAnyRequest()
    {
        var handler = new RecordingHandler(new TestClock(DateTimeOffset.UtcNow));
        var factory = new GitHubRemoteClientFactory(new TestClock(DateTimeOffset.UtcNow), new HandlerFactory(handler));
        var client = factory.Create(1234, 5678, "not a PEM");
        var error = Assert.Throws<ArgumentException>(() => GitHubAppJwt.Create(1234, "not a PEM", DateTimeOffset.UtcNow));
        Assert.Contains("clave privada", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
        Assert.NotNull(client);
    }

    [Fact]
    public async Task UnauthorizedInstallationMapsToInvalidCredentialsWithoutLoggingResponseBody()
    {
        using var rsa = RSA.Create(2048);
        var handler = new RecordingHandler(new TestClock(DateTimeOffset.UtcNow)) { RejectToken = true };
        var client = new GitHubRemoteClientFactory(new TestClock(DateTimeOffset.UtcNow), new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        var error = await Assert.ThrowsAsync<GitHubRemoteException>(() => client.GetInstallationRepositoriesAsync(CancellationToken.None));
        Assert.Equal(GitHubConnectionState.InvalidCredentials, error.State);
        Assert.DoesNotContain("private-response-secret", error.Message, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
    }

    [Fact]
    public async Task RateLimitIsRetriedWithABoundedRetryAfter()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { RateLimitNextRepositoryRequest = true };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        var repositories = await client.GetInstallationRepositoriesAsync(CancellationToken.None);
        Assert.Equal(2, repositories.Count);
        Assert.Equal(3, handler.Requests.Count(x => x.Method == HttpMethod.Get)); // 429, page 1, page 2
    }

    [Fact]
    public async Task SharedHttpGateBoundsRequestsAcrossInstallations()
    {
        using var rsa = RSA.Create(2048);
        var handler = new ConcurrencyHandler();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-18T12:00:00Z"));
        var factory = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler), 2);
        var clients = Enumerable.Range(1, 6).Select(installation => factory.Create(1234, installation, rsa.ExportRSAPrivateKeyPem())).ToArray();

        var responses = await Task.WhenAll(clients.Select(client => client.GetInstallationRepositoriesAsync(CancellationToken.None)));

        Assert.All(responses, response => Assert.Empty(response));
        Assert.Equal(2, handler.MaxConcurrentRequests);
    }

    [Fact]
    public async Task SharedHttpGateRemainsHeldWhileResponseBodyIsRead()
    {
        using var rsa = RSA.Create(2048);
        var handler = new SlowBodyConcurrencyHandler();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-18T12:00:00Z"));
        var factory = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler), 1);
        var clients = Enumerable.Range(1, 2).Select(installation => factory.Create(1234, installation, rsa.ExportRSAPrivateKeyPem())).ToArray();

        var responses = await Task.WhenAll(clients.Select(client => client.GetInstallationRepositoriesAsync(CancellationToken.None)));

        Assert.All(responses, response => Assert.Empty(response));
        Assert.Equal(1, handler.MaxConcurrentResponsesIncludingBody);
    }

    [Fact]
    public async Task DiagnosticsCountEveryAttemptAndCaptureAllowedHeadersWithoutSecrets()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { RateLimitNextRepositoryRequest = true };
        var attempts = new List<GitHubHttpAttempt>();
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem(), attempts.Add, "correlation-safe-id");

        _ = await client.GetInstallationRepositoriesAsync(CancellationToken.None);

        Assert.Equal(handler.Requests.Count, attempts.Count);
        Assert.Equal(4, attempts.Count); // token exchange, rate-limited page attempt, and two successful pages
        Assert.All(attempts, attempt => Assert.Equal("correlation-safe-id", attempt.CorrelationId));
        var limited = Assert.Single(attempts, attempt => attempt.HttpStatusCode == 429);
        Assert.Equal("Retried", limited.Result);
        Assert.Equal(GitHubSyncErrorCategory.PrimaryRateLimit, limited.ErrorCategory);
        Assert.Equal("request-test-id", attempts.First(attempt => attempt.HttpMethod == "GET").GitHubRequestId);
        Assert.All(attempts, attempt => Assert.DoesNotContain("ghs_simulated", attempt.SafeMessage ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PersistentRateLimitStopsAfterThreeAttempts()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { RateLimitEveryRepositoryRequest = true };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());

        var error = await Assert.ThrowsAsync<GitHubRemoteException>(() => client.GetInstallationRepositoriesAsync(CancellationToken.None));

        Assert.Equal(GitHubConnectionState.RateLimited, error.State);
        Assert.Equal(3, handler.Requests.Count(request => request.Method == HttpMethod.Get && request.Path.StartsWith("/installation/repositories", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task InstallationWithoutRepositoryAccessMapsToInsufficientPermissions()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { DenyRepositoryAccess = true };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        var error = await Assert.ThrowsAsync<GitHubRemoteException>(() => client.GetInstallationRepositoriesAsync(CancellationToken.None));
        Assert.Equal(GitHubConnectionState.InsufficientPermissions, error.State);
        Assert.DoesNotContain("private-response-secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NetworkFailureIsClassifiedAsOfflineWithoutLeakingTransportDetails()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { NetworkUnavailable = true };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        var error = await Assert.ThrowsAsync<GitHubRemoteException>(() => client.GetInstallationRepositoriesAsync(CancellationToken.None));
        Assert.Equal(GitHubConnectionState.Offline, error.State);
        Assert.DoesNotContain("proxy", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EmptyInstallationRepositoryListIsAValidResponse()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { EmptyRepositoryList = true };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());

        var repositories = await client.GetInstallationRepositoriesAsync(CancellationToken.None);

        Assert.Empty(repositories);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, GitHubConnectionState.InvalidCredentials)]
    [InlineData(HttpStatusCode.Forbidden, GitHubConnectionState.InsufficientPermissions)]
    [InlineData(HttpStatusCode.NotFound, GitHubConnectionState.Error)]
    [InlineData(HttpStatusCode.InternalServerError, GitHubConnectionState.Error)]
    [InlineData(HttpStatusCode.ServiceUnavailable, GitHubConnectionState.Offline)]
    public async Task RepositoryHttpErrorsAreClassifiedAndResponseBodiesAreRedacted(HttpStatusCode status, GitHubConnectionState expectedState)
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { RepositoryResponseStatus = status };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());

        var error = await Assert.ThrowsAsync<GitHubRemoteException>(() => client.GetInstallationRepositoriesAsync(CancellationToken.None));

        Assert.Equal(expectedState, error.State);
        Assert.DoesNotContain("private-response-secret", error.PublicMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RequestTimeoutIsClassifiedAsOfflineWithoutLeakingTransportDetails()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { Timeout = true };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());

        var error = await Assert.ThrowsAsync<GitHubRemoteException>(() => client.GetInstallationRepositoriesAsync(CancellationToken.None));

        Assert.Equal(GitHubConnectionState.Offline, error.State);
        Assert.DoesNotContain("sensitive-timeout-detail", error.PublicMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PullRequestsCanHaveNoReviewsOrMultipleReviews()
    {
        using var rsa = RSA.Create(2048);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var handler = new RecordingHandler(clock) { ReviewsPayload = "[]" };
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());

        var withoutReviews = await client.GetRepositoryItemsAsync("octo", "sample", CancellationToken.None);
        Assert.DoesNotContain(withoutReviews, item => item.Kind == GitHubItemKind.Review);

        handler.ReviewsPayload = "[{\"id\":5,\"state\":\"APPROVED\",\"commit_id\":\"abc123\"},{\"id\":6,\"state\":\"CHANGES_REQUESTED\",\"commit_id\":\"def456\"}]";
        var withMultipleReviews = await client.GetRepositoryItemsAsync("octo", "sample", CancellationToken.None);
        Assert.Equal(2, withMultipleReviews.Count(item => item.Kind == GitHubItemKind.Review));
    }

    [Fact]
    public async Task CancellationWhileWaitingForSharedHttpGateDoesNotConsumePermit()
    {
        using var rsa = RSA.Create(2048);
        var handler = new CancellationBarrierHandler(blockFirstRepositoryRequest: true);
        var factory = new GitHubRemoteClientFactory(new TestClock(DateTimeOffset.UtcNow), new HandlerFactory(handler), 1);
        var first = factory.Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        var second = factory.Create(1234, 5679, rsa.ExportRSAPrivateKeyPem());
        var firstTask = first.GetInstallationRepositoriesAsync(CancellationToken.None);
        await handler.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();
        var waitingTask = second.GetInstallationRepositoriesAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waitingTask);
        handler.Release.TrySetResult();
        Assert.Empty(await firstTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(await second.GetInstallationRepositoriesAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task CancellationDuringHttpRequestDoesNotRetryAndReleasesPermit()
    {
        using var rsa = RSA.Create(2048);
        var handler = new CancellationBarrierHandler(blockFirstRepositoryRequest: true);
        var factory = new GitHubRemoteClientFactory(new TestClock(DateTimeOffset.UtcNow), new HandlerFactory(handler), 1);
        var client = factory.Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        using var cancellation = new CancellationTokenSource();
        var request = client.GetInstallationRepositoriesAsync(cancellation.Token);
        await handler.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.RepositoryRequests);
        handler.Release.TrySetResult();
        Assert.Empty(await client.GetInstallationRepositoriesAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task CancellationDuringResponseBodyReadDisposesResponseAndReleasesPermit()
    {
        using var rsa = RSA.Create(2048);
        var handler = new CancellationBarrierHandler(blockFirstRepositoryBody: true);
        var factory = new GitHubRemoteClientFactory(new TestClock(DateTimeOffset.UtcNow), new HandlerFactory(handler), 1);
        var client = factory.Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        using var cancellation = new CancellationTokenSource();
        var request = client.GetInstallationRepositoriesAsync(cancellation.Token);
        await handler.BodyBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.RepositoryRequests);
        handler.Release.TrySetResult();
        Assert.Empty(await client.GetInstallationRepositoriesAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task CancellationBetweenPagesDoesNotRequestFurtherPages()
    {
        using var rsa = RSA.Create(2048);
        var handler = new CancellationBarrierHandler(blockSecondPage: true);
        var client = new GitHubRemoteClientFactory(new TestClock(DateTimeOffset.UtcNow), new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem());
        using var cancellation = new CancellationTokenSource();
        var request = client.GetInstallationRepositoriesAsync(cancellation.Token);
        await handler.SecondPageBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(2, handler.RepositoryRequests);
        handler.Release.TrySetResult();
    }

    [Fact]
    public async Task CancellationDuringRetryBackoffStopsBeforeAnotherHttpAttempt()
    {
        using var rsa = RSA.Create(2048);
        var clock = new ControlledTimeProvider(DateTimeOffset.UtcNow);
        var handler = new CancellationBarrierHandler(failFirstRepositoryRequest: true);
        using var cancellation = new CancellationTokenSource();
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem(), attempt =>
        {
            if (attempt.Result == "Retried") clock.FirstTimerCreated.TrySetResult();
        });
        var request = client.GetInstallationRepositoriesAsync(cancellation.Token);
        await clock.FirstTimerCreated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.RepositoryRequests);
    }

    [Fact]
    public async Task CancellationDuringRateLimitWaitStopsBeforeAnotherHttpAttempt()
    {
        using var rsa = RSA.Create(2048);
        var clock = new ControlledTimeProvider(DateTimeOffset.UtcNow);
        var handler = new CancellationBarrierHandler(rateLimitFirstRepositoryRequest: true);
        using var cancellation = new CancellationTokenSource();
        var client = new GitHubRemoteClientFactory(clock, new HandlerFactory(handler)).Create(1234, 5678, rsa.ExportRSAPrivateKeyPem(), attempt =>
        {
            if (attempt.ErrorCategory == GitHubSyncErrorCategory.PrimaryRateLimit) clock.FirstTimerCreated.TrySetResult();
        });
        var request = client.GetInstallationRepositoriesAsync(cancellation.Token);
        await clock.FirstTimerCreated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.RepositoryRequests);
    }

    private static byte[] DecodeBase64Url(string value) => Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4));

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class ControlledTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private readonly DateTimeOffset _now = now;
        public TaskCompletionSource FirstTimerCreated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override DateTimeOffset GetUtcNow() => _now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            FirstTimerCreated.TrySetResult();
            return new DeferredTimer(callback, state);
        }
    }

    private sealed class DeferredTimer(TimerCallback callback, object? state) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public bool Fire() { callback(state); return true; }
    }

    private sealed class CancellationBarrierHandler(bool blockFirstRepositoryRequest = false, bool blockFirstRepositoryBody = false,
        bool blockSecondPage = false, bool failFirstRepositoryRequest = false, bool rateLimitFirstRepositoryRequest = false) : HttpMessageHandler
    {
        private int _repositoryRequests;
        private int _blockedRequestUsed;
        public int RepositoryRequests => Volatile.Read(ref _repositoryRequests);
        public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource BodyBlocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondPageBlocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("access_tokens", StringComparison.Ordinal))
                return Json(HttpStatusCode.Created, "{\"token\":\"simulated\",\"expires_at\":\"2030-11-18T12:10:00Z\"}");

            var count = Interlocked.Increment(ref _repositoryRequests);
            if (blockFirstRepositoryRequest && count == 1 && Interlocked.Exchange(ref _blockedRequestUsed, 1) == 0)
            {
                Blocked.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            if (blockSecondPage && request.RequestUri.Query.Contains("page=2", StringComparison.Ordinal))
            {
                SecondPageBlocked.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            if (failFirstRepositoryRequest && count == 1) return Json(HttpStatusCode.InternalServerError, "{}");
            if (rateLimitFirstRepositoryRequest && count == 1)
            {
                var response = Json((HttpStatusCode)429, "{\"message\":\"limited\"}");
                response.Headers.Add("Retry-After", "120");
                return response;
            }
            if (blockFirstRepositoryBody && count == 1)
            {
                var content = new CancellationAwareContent(BodyBlocked, Release);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }
            var page = request.RequestUri.Query.Contains("page=2", StringComparison.Ordinal);
            var result = Json(HttpStatusCode.OK, page ? "{\"repositories\":[]}" : "{\"repositories\":[]} ");
            if (!page && (blockSecondPage || failFirstRepositoryRequest || rateLimitFirstRepositoryRequest))
                result.Headers.Add("Link", "<https://api.github.com/installation/repositories?per_page=100&page=2>; rel=\"next\"");
            return result;
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class CancellationAwareContent(TaskCompletionSource entered, TaskCompletionSource release) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => await WriteAsync(stream, CancellationToken.None);
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context, CancellationToken cancellationToken) => await WriteAsync(stream, cancellationToken);
        private async Task WriteAsync(Stream stream, CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            await stream.WriteAsync(Encoding.UTF8.GetBytes("{\"repositories\":[]}"), cancellationToken);
        }
        protected override bool TryComputeLength(out long length) { length = -1; return false; }
    }

    private sealed class HandlerFactory(HttpMessageHandler handler) : IGitHubHttpClientFactory
    {
        public HttpClient CreateClient() => new(handler, disposeHandler: false);
    }

    private sealed class ConcurrencyHandler : HttpMessageHandler
    {
        private int _active;
        private int _maximum;
        public int MaxConcurrentRequests => Volatile.Read(ref _maximum);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            var current = Volatile.Read(ref _maximum);
            while (active > current)
            {
                var observed = Interlocked.CompareExchange(ref _maximum, active, current);
                if (observed == current) break;
                current = observed;
            }
            try
            {
                await Task.Delay(15, cancellationToken);
                var body = request.RequestUri!.AbsolutePath.EndsWith("access_tokens", StringComparison.Ordinal)
                    ? "{\"token\":\"ghs_simulated\",\"expires_at\":\"2026-11-18T12:10:00Z\"}"
                    : "{\"repositories\":[]}";
                return new HttpResponseMessage(request.RequestUri.AbsolutePath.EndsWith("access_tokens", StringComparison.Ordinal) ? HttpStatusCode.Created : HttpStatusCode.OK)
                { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }
            finally { Interlocked.Decrement(ref _active); }
        }
    }

    private sealed class SlowBodyConcurrencyHandler : HttpMessageHandler
    {
        private int _activeResponses;
        private int _maximum;
        public int MaxConcurrentResponsesIncludingBody => Volatile.Read(ref _maximum);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _activeResponses);
            var current = Volatile.Read(ref _maximum);
            while (active > current)
            {
                var observed = Interlocked.CompareExchange(ref _maximum, active, current);
                if (observed == current) break;
                current = observed;
            }

            var tokenEndpoint = request.RequestUri!.AbsolutePath.EndsWith("access_tokens", StringComparison.Ordinal);
            var body = tokenEndpoint
                ? "{\"token\":\"ghs_simulated\",\"expires_at\":\"2030-11-18T12:10:00Z\"}"
                : "{\"repositories\":[]}";
            var content = new SlowTrackingContent(body, () => Interlocked.Decrement(ref _activeResponses));
            return Task.FromResult(new HttpResponseMessage(tokenEndpoint ? HttpStatusCode.Created : HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class SlowTrackingContent(string body, Action completed) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            try
            {
                await Task.Delay(30);
                await stream.WriteAsync(Encoding.UTF8.GetBytes(body));
            }
            finally { completed(); }
        }

        protected override bool TryComputeLength(out long length) { length = -1; return false; }
    }

    private sealed class RecordingHandler(TestClock clock) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];
        public bool RejectToken { get; init; }
        public bool RateLimitNextRepositoryRequest { get; set; }
        public bool DenyRepositoryAccess { get; init; }
        public bool NetworkUnavailable { get; init; }
        public bool Timeout { get; init; }
        public bool EmptyRepositoryList { get; init; }
        public bool RateLimitEveryRepositoryRequest { get; init; }
        public HttpStatusCode? RepositoryResponseStatus { get; init; }
        public string? ReviewsPayload { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(new RecordedRequest(request.Method, path, request.Headers.Authorization?.Parameter));
            if (NetworkUnavailable) throw new HttpRequestException("simulated proxy endpoint must not be exposed");
            if (path.Contains("/access_tokens", StringComparison.Ordinal)) return Task.FromResult(RejectToken ? Json(HttpStatusCode.Unauthorized, "private-response-secret") : Json(HttpStatusCode.Created, $"{{\"token\":\"ghs_simulated\",\"expires_at\":\"{clock.GetUtcNow().AddMinutes(10):O}\"}}"));
            if (Timeout) throw new TaskCanceledException("sensitive-timeout-detail");
            if (path.StartsWith("/installation/repositories", StringComparison.Ordinal))
            {
                if (RepositoryResponseStatus is { } responseStatus)
                {
                    var errorResponse = Json(responseStatus, "private-response-secret");
                    if (responseStatus == HttpStatusCode.Forbidden) errorResponse.Headers.Add("X-RateLimit-Remaining", "100");
                    return Task.FromResult(errorResponse);
                }
                if (DenyRepositoryAccess) { var denied = Json(HttpStatusCode.Forbidden, "private-response-secret"); denied.Headers.Add("X-RateLimit-Remaining", "100"); return Task.FromResult(denied); }
                if (RateLimitEveryRepositoryRequest) { var limited = Json((HttpStatusCode)429, "private-response-secret"); limited.Headers.Add("Retry-After", "0"); return Task.FromResult(limited); }
                if (RateLimitNextRepositoryRequest) { RateLimitNextRepositoryRequest = false; var limited = Json((HttpStatusCode)429, "{\"message\":\"rate limited\"}"); limited.Headers.Add("Retry-After", "0"); return Task.FromResult(limited); }
                if (EmptyRepositoryList) return Task.FromResult(Json(HttpStatusCode.OK, "{\"repositories\":[]}"));
                var second = path.Contains("page=2", StringComparison.Ordinal);
                var response = Json(HttpStatusCode.OK, second
                    ? "{\"repositories\":[{\"id\":44,\"name\":\"renamed-private\",\"full_name\":\"octo/renamed-private\",\"private\":false,\"default_branch\":\"main\",\"owner\":{\"login\":\"octo\"}}]}"
                    : "{\"repositories\":[{\"id\":43,\"name\":\"sample\",\"full_name\":\"octo/sample\",\"private\":true,\"default_branch\":\"main\",\"owner\":{\"login\":\"octo\"}}]}");
                if (!second) response.Headers.Add("Link", "<https://api.github.com/installation/repositories?per_page=100&page=2>; rel=\"next\"");
                return Task.FromResult(response);
            }
            if (path.Contains("/branches?", StringComparison.Ordinal)) return Task.FromResult(Json(HttpStatusCode.OK, "[]"));
            if (path.Contains("/commits?", StringComparison.Ordinal)) return Task.FromResult(Json(HttpStatusCode.OK, "[{\"sha\":\"abc123\",\"html_url\":\"https://github.com/octo/sample/commit/abc123\",\"commit\":{\"message\":\"ABC-1 change\",\"author\":{\"date\":\"2026-11-18T12:00:00Z\"}}}]"));
            if (path.Contains("/pulls?", StringComparison.Ordinal)) return Task.FromResult(Json(HttpStatusCode.OK, "[{\"number\":2,\"title\":\"ABC-1 fix\",\"state\":\"open\",\"merged_at\":null,\"updated_at\":\"2026-11-18T12:00:00Z\",\"html_url\":\"https://github.com/octo/sample/pull/2\",\"head\":{\"sha\":\"abc123\",\"ref\":\"ABC-1-fix\"}},{\"number\":3,\"title\":\"closed PR\",\"state\":\"closed\",\"merged_at\":null,\"updated_at\":\"2026-11-18T12:00:00Z\",\"head\":{\"sha\":\"abc123\",\"ref\":\"bugfix\"}},{\"number\":4,\"title\":\"merged PR\",\"state\":\"closed\",\"merged_at\":\"2026-11-18T12:00:00Z\",\"updated_at\":\"2026-11-18T12:00:00Z\",\"head\":{\"sha\":\"abc123\",\"ref\":\"feature\"}}]"));
            if (path.Contains("/reviews?", StringComparison.Ordinal))
            {
                var reviews = path.Contains("/pulls/2/reviews", StringComparison.Ordinal)
                    ? ReviewsPayload ?? "[{\"id\":5,\"state\":\"APPROVED\",\"commit_id\":\"abc123\",\"html_url\":\"https://github.com/octo/sample/pull/2\",\"submitted_at\":\"2026-11-18T12:00:00Z\"}]"
                    : "[]";
                return Task.FromResult(Json(HttpStatusCode.OK, reviews));
            }
            if (path.Contains("/statuses?", StringComparison.Ordinal)) return Task.FromResult(Json(HttpStatusCode.OK, "[{\"id\":6,\"context\":\"unit\",\"state\":\"pending\",\"created_at\":\"2026-11-18T12:00:00Z\"},{\"id\":7,\"context\":\"build\",\"state\":\"success\",\"created_at\":\"2026-11-18T12:00:00Z\"},{\"id\":8,\"context\":\"test\",\"state\":\"failure\",\"created_at\":\"2026-11-18T12:00:00Z\"}]"));
            if (path.Contains("/check-runs?", StringComparison.Ordinal)) return Task.FromResult(Json(HttpStatusCode.OK, "{\"check_runs\":[{\"id\":7,\"name\":\"build\",\"status\":\"queued\",\"conclusion\":null,\"started_at\":null},{\"id\":8,\"name\":\"test\",\"status\":\"completed\",\"conclusion\":\"success\",\"started_at\":\"2026-11-18T12:00:00Z\"},{\"id\":9,\"name\":\"lint\",\"status\":\"completed\",\"conclusion\":\"failure\",\"started_at\":\"2026-11-18T12:00:00Z\"}]}"));
            if (path.Contains("/actions/runs?", StringComparison.Ordinal)) return Task.FromResult(Json(HttpStatusCode.OK, "{\"workflow_runs\":[{\"id\":8,\"name\":\"CI\",\"status\":\"in_progress\",\"conclusion\":null,\"head_sha\":\"abc123\",\"head_branch\":\"main\",\"html_url\":\"https://github.com/octo/sample/actions/runs/8\",\"updated_at\":\"2026-11-18T12:00:00Z\"},{\"id\":9,\"name\":\"CI success\",\"status\":\"completed\",\"conclusion\":\"success\",\"head_sha\":\"abc123\",\"head_branch\":\"main\",\"updated_at\":\"2026-11-18T12:00:00Z\"},{\"id\":10,\"name\":\"CI failed\",\"status\":\"completed\",\"conclusion\":\"failure\",\"head_sha\":\"abc123\",\"head_branch\":\"main\",\"updated_at\":\"2026-11-18T12:00:00Z\"}]}"));
            return Task.FromResult(Json(HttpStatusCode.OK, "[]"));
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            response.Headers.Add("X-GitHub-Request-Id", "request-test-id");
            response.Headers.Add("X-RateLimit-Limit", "5000");
            return response;
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, string Path, string? Authorization);
}
