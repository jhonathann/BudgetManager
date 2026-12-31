using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Api.Tests.Hosting;

public class WebAppTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> PagesInEachEnvironment => new()
    {
        { "Development", "/" }, { "Development", "/members" }, { "Development", "/some/deep/page" },
        { "Production", "/" }, { "Production", "/members" }, { "Production", "/some/deep/page" },
    };

    [Theory]
    [MemberData(nameof(PagesInEachEnvironment))]
    public async Task Every_page_outside_the_api_loads_the_web_app(string environment, string path)
    {
        await using var factory = Factory(environment);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache, "The app's page must be revalidated, so a new version is found.");
        Assert.Contains($"<title>{AppName.Value}</title>", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task The_web_app_files_are_public(string environment)
    {
        // Fingerprinted files are cached for good only from a published build's list of files (checked on the
        // image); a test build serves every file revalidated.
        await using var factory = Factory(environment);
        using var client = factory.CreateClient();
        var fingerprinted = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText!.TrimStart('/'))
            .First(p => Regex.IsMatch(p, @"^_framework/BudgetManager\.Ui\.[a-z0-9]+\.wasm$"));

        using var worker = await client.GetAsync(new Uri("/service-worker.js", UriKind.Relative), Ct);
        using var styles = await client.GetAsync(new Uri("/_content/MudBlazor/MudBlazor.min.css", UriKind.Relative), Ct);
        using var assembly = await client.GetAsync(new Uri("/" + fingerprinted, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, worker.StatusCode);
        Assert.True(worker.Headers.CacheControl?.NoCache);
        Assert.Equal(HttpStatusCode.OK, styles.StatusCode);
        Assert.Equal(HttpStatusCode.OK, assembly.StatusCode);
    }

    [Theory]
    [InlineData("/_content/BudgetManager.Ui/budget.css", "text/css")]
    [InlineData("/_content/BudgetManager.Ui/fonts/inter-latin-wght-normal.woff2", "font/woff2")]
    [InlineData("/_content/BudgetManager.Ui/fonts/space-grotesk-latin-wght-normal.woff2", "font/woff2")]
    [InlineData("/_content/BudgetManager.Ui/host.css", "text/css")]
    [InlineData("/favicon-48.png", "image/png")]
    [InlineData("/icon-192.png", "image/png")]
    [InlineData("/apple-touch-icon.png", "image/png")]
    [InlineData("/_content/BudgetManager.Ui/teddy-256.png", "image/png")] // the loading screen's icon (#127)
    public async Task The_look_s_files_named_by_the_page_are_served(string path, string type)
    {
        // index.html names these (D28, #91): a missing one only shows as the device's font or MudBlazor's colours.
        await using var factory = Factory("Production");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
        Assert.Matches($"(href|src)=\"{Regex.Escape(path.TrimStart('/'))}\"", await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct));
    }

    [Fact]
    public async Task The_installed_app_is_named_as_the_screens_say_and_each_icon_is_the_size_it_claims()
    {
        await using var factory = Factory("Production");
        using var client = factory.CreateClient();

        using var manifest = JsonDocument.Parse(await client.GetStringAsync(new Uri("/manifest.webmanifest", UriKind.Relative), Ct));

        var root = manifest.RootElement;
        Assert.Equal((AppName.Value, AppName.Value), (root.GetProperty("name").GetString(), root.GetProperty("short_name").GetString()));
        var icons = root.GetProperty("icons").EnumerateArray()
            .Select(i => (Src: i.GetProperty("src").GetString()!, Size: i.GetProperty("sizes").GetString()!)).ToList();
        Assert.Contains(("icon-maskable-512.png", "512x512"), icons);
        string[] named = ["favicon-48.png 48x48", "icon-192.png 192x192", "apple-touch-icon.png 180x180", "_content/BudgetManager.Ui/teddy-96.png 96x96"];
        foreach (var (src, size) in icons.Concat(named.Select(n => (Src: n.Split(' ')[0], Size: n.Split(' ')[1]))))
        {
            using var response = await client.GetAsync(new Uri("/" + src, UriKind.Relative), Ct);
            Assert.Equal((HttpStatusCode.OK, "image/png"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
            var png = await response.Content.ReadAsByteArrayAsync(Ct); // a PNG's width and height are bytes 16 to 23
            Assert.Equal(size, $"{BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))}x{BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))}");
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task The_site_says_only_the_released_teddy_may_open_its_links(string environment)
    {
        // #122: Android reads this, signed in to nothing, before it lets Teddy open the pairing links. The id and the
        // certificate are the ones the releases have (D33); any other, and the links go on opening the browser.
        await using var factory = Factory(environment);
        using var client = factory.CreateClient();
        var id = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", "BudgetManager.Mobile.csproj"))
            .Descendants("ApplicationId").Single(e => e.Parent!.Attribute("Condition") is null).Value;
        var certificate = Regex.Match(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Android", "release.yml"), Ct),
            "RELEASE_CERT_SHA256: ([0-9a-f]{64})").Groups[1].Value;

        using var response = await client.GetAsync(new Uri("/.well-known/assetlinks.json", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        using var statements = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var statement = Assert.Single(statements.RootElement.EnumerateArray());
        Assert.Equal("delegate_permission/common.handle_all_urls", Assert.Single(statement.GetProperty("relation").EnumerateArray()).GetString());
        var target = statement.GetProperty("target");
        Assert.Equal(("android_app", id), (target.GetProperty("namespace").GetString(), target.GetProperty("package_name").GetString()));
        var fingerprint = Assert.Single(target.GetProperty("sha256_cert_fingerprints").EnumerateArray()).GetString()!;
        Assert.Matches("^([0-9A-F]{2}:){31}[0-9A-F]{2}$", fingerprint); // the form Android asks for
        Assert.Equal(certificate, fingerprint.Replace(":", "", StringComparison.Ordinal), ignoreCase: true);
    }

    [Theory]
    [InlineData("/favicon.ico")]
    [InlineData("/missing.js")]
    [InlineData("/members/a.b")]
    public async Task Unknown_files_outside_the_api_get_404(string path)
    {
        await using var factory = Factory("Production");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("GET", "/api")]
    [InlineData("GET", "/api/no-such-endpoint")]
    [InlineData("POST", "/api/members/no-such-thing/x")]
    [InlineData("GET", "/api/file.json")]
    [InlineData("GET", "/api/auth/token")] // a real path with the wrong method: 404 too (D28)
    public async Task Unknown_api_paths_get_a_404_problem_never_the_app(string method, string path)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative)), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(404, (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Status);
    }

    [Fact]
    public async Task The_app_page_has_no_inline_scripts()
    {
        // The security policy runs only this origin's script files; an inline script would be blocked.
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var page = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);

        Assert.DoesNotMatch(new Regex("<script(?![^>]*\\ssrc=)[^>]*>", RegexOptions.IgnoreCase), page);
        Assert.Contains("<script src=\"js/register-service-worker.js\"></script>", page, StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> Factory(string environment) =>
        new ApiFactory(postgres.ConnectionString).WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting(BudgetManager.Api.Hosting.ReverseProxy.NetworkSetting, "172.30.0.2/32");
        });
}
