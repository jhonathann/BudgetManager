using BudgetManager.Api.Hosting;

namespace BudgetManager.Api.Tests.Hosting;

public class SecurityHeadersTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/")]
    [InlineData("/api/me")]
    [InlineData("/api/no-such-endpoint")]
    [InlineData("/health")]
    [InlineData("/favicon.ico")]
    public async Task Every_response_carries_the_security_headers(string path)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(SecurityHeaders.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal(SecurityHeaders.CrossOriginOpenerPolicy, Assert.Single(response.Headers.GetValues("Cross-Origin-Opener-Policy")));
        Assert.Equal(SecurityHeaders.PermissionsPolicy, Assert.Single(response.Headers.GetValues("Permissions-Policy")));
    }

    [Fact]
    public void The_offline_worker_serves_cached_pages_with_the_same_headers()
    {
        // The published worker re-adds these to pages it serves from its cache; it can't read SecurityHeaders.
        var worker = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "BudgetManager.Web", "wwwroot", "service-worker.published.js"));

        Assert.Contains($"'Content-Security-Policy': \"{SecurityHeaders.ContentSecurityPolicy}\"", worker, StringComparison.Ordinal);
        Assert.Contains($"'Cross-Origin-Opener-Policy': '{SecurityHeaders.CrossOriginOpenerPolicy}'", worker, StringComparison.Ordinal);
        Assert.Contains($"'Permissions-Policy': '{SecurityHeaders.PermissionsPolicy}'", worker, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "BudgetManager.slnx")))
        {
            directory = directory.Parent;
        }

        return directory.FullName;
    }
}
