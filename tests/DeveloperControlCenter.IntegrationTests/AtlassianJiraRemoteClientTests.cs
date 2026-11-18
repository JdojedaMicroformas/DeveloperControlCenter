using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Jira;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class AtlassianJiraRemoteClientTests
{
    [Fact]
    public async Task Personal_token_uses_site_https_basic_auth_and_current_user_read_endpoint()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{\"accountId\":\"acct-1\",\"displayName\":\"Local user\"}"));
        using var http = new HttpClient(handler);
        var client = new AtlassianJiraRemoteClient(http, new Uri("https://work.atlassian.net/rest/api/3/"), JiraAuthenticationMode.PersonalApiTokenBasic, "dev@example.com", "api-token-secret");

        var user = await client.GetCurrentUserAsync(CancellationToken.None);

        Assert.Equal("acct-1", user.AccountId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://work.atlassian.net/rest/api/3/myself", request.Uri!.ToString());
        Assert.Equal("Basic", request.Authorization!.Scheme);
        Assert.Equal("dev@example.com:api-token-secret", Encoding.UTF8.GetString(Convert.FromBase64String(request.Authorization.Parameter!)));
    }

    [Fact]
    public async Task Scoped_service_account_uses_fixed_gateway_and_bearer_token()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{\"accountId\":\"svc-1\",\"displayName\":\"Service account\"}"));
        using var http = new HttpClient(handler);
        var client = new AtlassianJiraRemoteClient(http, new Uri($"https://api.atlassian.com/ex/jira/{Guid.Parse("70ac2011-887f-47bd-bc7c-66c90e4c815b")}/rest/api/3/"), JiraAuthenticationMode.ScopedServiceAccountBearer, null, "scoped-token");

        await client.GetCurrentUserAsync(CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.StartsWith("https://api.atlassian.com/ex/jira/", request.Uri!.ToString());
        Assert.Equal("Bearer", request.Authorization!.Scheme);
        Assert.Equal("scoped-token", request.Authorization.Parameter);
    }

    [Fact]
    public async Task Enhanced_jql_search_posts_next_page_token_without_using_legacy_search_endpoint()
    {
        var handler = new RecordingHandler(request =>
        {
            var hasCursor = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult().Contains("cursor-2", StringComparison.Ordinal);
            return Json(HttpStatusCode.OK, hasCursor ? "{\"issues\":[]}" : "{\"issues\":[],\"nextPageToken\":\"cursor-2\"}");
        });
        using var http = new HttpClient(handler);
        var client = new AtlassianJiraRemoteClient(http, new Uri("https://work.atlassian.net/rest/api/3/"), JiraAuthenticationMode.PersonalApiTokenBasic, "dev@example.com", "token");

        var first = await client.SearchIssuesAsync("assignee = currentUser()", ["summary", "updated"], 100, null, CancellationToken.None);
        var second = await client.SearchIssuesAsync("assignee = currentUser()", ["summary", "updated"], 100, first.NextPageToken, CancellationToken.None);

        Assert.Equal("cursor-2", first.NextPageToken);
        Assert.Null(second.NextPageToken);
        Assert.All(handler.Requests, request => { Assert.Equal(HttpMethod.Post, request.Method); Assert.EndsWith("/search/jql", request.Uri!.AbsolutePath); Assert.DoesNotContain("/rest/api/3/search?", request.Uri.ToString()); });
        using var body = JsonDocument.Parse(handler.Requests[1].Body!);
        Assert.Equal("cursor-2", body.RootElement.GetProperty("nextPageToken").GetString());
        Assert.Equal("assignee = currentUser()", body.RootElement.GetProperty("jql").GetString());
    }

    [Fact]
    public async Task Project_search_uses_start_at_contract_and_parses_pagebean()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{\"startAt\":50,\"maxResults\":50,\"total\":51,\"values\":[{\"id\":\"100\",\"key\":\"APP\",\"name\":\"Application\"}]}"));
        using var http = new HttpClient(handler);
        var client = new AtlassianJiraRemoteClient(http, new Uri("https://work.atlassian.net/rest/api/3/"), JiraAuthenticationMode.PersonalApiTokenBasic, "dev@example.com", "token");

        var page = await client.SearchProjectsAsync(50, 50, CancellationToken.None);

        Assert.Equal(50, page.StartAt); Assert.Equal(51, page.Total); Assert.Equal("APP", Assert.Single(page.Projects).ProjectKey);
        var request = Assert.Single(handler.Requests); Assert.Contains("/project/search?startAt=50", request.Uri!.ToString()); Assert.Equal(HttpMethod.Get, request.Method);
    }

    [Fact]
    public async Task Rejects_redirects_and_retries_a_rate_limit_with_retry_after()
    {
        var redirectHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://evil.example/collect") } });
        using var redirectHttp = new HttpClient(redirectHandler);
        var redirectClient = new AtlassianJiraRemoteClient(redirectHttp, new Uri("https://work.atlassian.net/rest/api/3/"), JiraAuthenticationMode.PersonalApiTokenBasic, "dev@example.com", "token");
        var redirect = await Assert.ThrowsAsync<JiraRemoteException>(() => redirectClient.GetCurrentUserAsync(CancellationToken.None));
        Assert.Equal(JiraConnectionState.RedirectBlocked, redirect.State); Assert.Single(redirectHandler.Requests);

        var attempts = 0;
        var retryHandler = new RecordingHandler(_ => ++attempts == 1 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero) } } : Json(HttpStatusCode.OK, "{\"accountId\":\"acct-1\",\"displayName\":\"User\"}"));
        using var retryHttp = new HttpClient(retryHandler);
        var retryClient = new AtlassianJiraRemoteClient(retryHttp, new Uri("https://work.atlassian.net/rest/api/3/"), JiraAuthenticationMode.PersonalApiTokenBasic, "dev@example.com", "token");
        await retryClient.GetCurrentUserAsync(CancellationToken.None);
        Assert.Equal(2, retryHandler.Requests.Count);
    }

    [Fact]
    public void Factory_rejects_database_configuration_that_is_not_an_atlassian_https_host()
    {
        using var factory = new AtlassianJiraRemoteClientFactory();
        var instance = new JiraInstance { Name = "Tampered local row", SiteUrl = "https://attacker.example", AuthenticationMode = JiraAuthenticationMode.PersonalApiTokenBasic, AccountEmail = "dev@example.com" };
        Assert.Throws<ArgumentException>(() => factory.Create(instance, "token"));
    }

    [Fact]
    public async Task Network_failure_is_reported_as_offline_without_exposing_transport_details()
    {
        var handler = new RecordingHandler(_ => throw new HttpRequestException("private transport detail"));
        using var http = new HttpClient(handler);
        var client = new AtlassianJiraRemoteClient(http, new Uri("https://work.atlassian.net/rest/api/3/"), JiraAuthenticationMode.PersonalApiTokenBasic, "dev@example.com", "token");
        var error = await Assert.ThrowsAsync<JiraRemoteException>(() => client.GetCurrentUserAsync(CancellationToken.None));
        Assert.Equal(JiraConnectionState.Offline, error.State);
        Assert.DoesNotContain("private transport detail", error.Message);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed record CapturedRequest(HttpMethod Method, Uri? Uri, AuthenticationHeaderValue? Authorization, string? Body);
    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri, request.Headers.Authorization, body));
            return respond(request);
        }
    }
}
