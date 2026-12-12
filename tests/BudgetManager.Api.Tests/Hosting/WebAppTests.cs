using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using BudgetManager.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace BudgetManager.Api.Tests.Hosting;

public class WebAppTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/")]
    [InlineData("/members")]
    [InlineData("/some/deep/page")]
    public async Task Every_path_outside_the_api_loads_the_web_app(string path)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache, "The app's page must be revalidated, so a new version is picked up.");
        Assert.Contains("<title>Presupuesto</title>", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_web_app_files_are_public()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var manifest = await client.GetAsync(new Uri("/manifest.webmanifest", UriKind.Relative), Ct);
        using var styles = await client.GetAsync(new Uri("/_content/MudBlazor/MudBlazor.min.css", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, manifest.StatusCode);
        Assert.Equal(HttpStatusCode.OK, styles.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/no-such-endpoint")]
    [InlineData("POST", "/api/members/no-such-thing/x")]
    [InlineData("GET", "/api/file.json")]
    public async Task Unknown_api_paths_get_a_404_problem_never_the_app(string method, string path)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative)), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(404, (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Status);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/me")]
    [InlineData("/health")]
    public async Task Every_response_carries_the_security_policy(string path)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(ContentSecurityPolicy.Policy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task The_app_page_has_no_inline_scripts()
    {
        // The policy runs only this origin's script files; an inline script would be blocked in the browser.
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var page = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);

        Assert.DoesNotMatch(new Regex("<script(?![^>]*\\ssrc=)[^>]*>", RegexOptions.IgnoreCase), page);
        Assert.Contains("<script src=\"_framework/blazor.webassembly.js\"></script>", page, StringComparison.Ordinal);
    }
}
