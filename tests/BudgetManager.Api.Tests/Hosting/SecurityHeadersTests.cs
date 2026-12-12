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
}
