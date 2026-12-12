using System.Net;

namespace BudgetManager.Api.Tests.Hosting;

public class ApiResponsesTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/me", HttpStatusCode.Unauthorized)]
    [InlineData("/api/no-such-endpoint", HttpStatusCode.Unauthorized)]
    [InlineData("/API/me", HttpStatusCode.Unauthorized)]
    public async Task Every_api_response_is_never_stored(string path, HttpStatusCode status)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Paths_outside_the_api_are_not_marked()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        // The web app's paths (D28); the health checks set their own caching.
        using var response = await client.GetAsync(new Uri("/apiary", UriKind.Relative), Ct);

        Assert.Null(response.Headers.CacheControl);
    }
}
