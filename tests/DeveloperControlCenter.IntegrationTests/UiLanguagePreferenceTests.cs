using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using DeveloperControlCenter.Api;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class UiLanguagePreferenceTests
{
    private const string Endpoint = "/api/preferences/language";

    [Fact]
    public async Task AppliesLanguageToHostAndRestoresItWhenRestarted()
    {
        var root = Path.Combine(Path.GetTempPath(), "dcc-ui-language-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "test.db");
        try
        {
            using (var app = new PreferenceFactory(databasePath))
            using (var client = app.CreateClient())
            {
                using var initial = await client.GetAsync(Endpoint);
                Assert.True(initial.Headers.CacheControl?.NoStore);
                Assert.Null((await initial.Content.ReadFromJsonAsync<Preference>())?.Language);
                var preference = app.Services.GetRequiredService<UiLanguagePreference>();
                using var english = await client.PutAsJsonAsync(Endpoint, new Preference("en"));
                Assert.Equal(HttpStatusCode.NoContent, english.StatusCode);
                Assert.Equal("en", preference.Language);
                using var spanish = await client.PutAsJsonAsync(Endpoint, new Preference("es"));
                Assert.Equal(HttpStatusCode.NoContent, spanish.StatusCode);
                Assert.Equal("es", preference.Language);

                using var invalid = await client.PutAsJsonAsync(Endpoint, new Preference("fr"));
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                using var crossOrigin = new HttpRequestMessage(HttpMethod.Put, Endpoint)
                {
                    Content = JsonContent.Create(new Preference("en")),
                };
                crossOrigin.Headers.Add("Origin", "https://example.com");
                using var forbidden = await client.SendAsync(crossOrigin);
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
                Assert.Equal("es", preference.Language);
            }
            using var restarted = new PreferenceFactory(databasePath);
            using var restartedClient = restarted.CreateClient();
            Assert.Equal("es", (await restartedClient.GetFromJsonAsync<Preference>(Endpoint))?.Language);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed record Preference(string? Language);

    private sealed class PreferenceFactory(string databasePath) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            TestingSqliteDatabase.ConfigureHost(builder, databasePath);
    }
}
