using System.Net;

namespace BudgetManager.Api.Tests;

/// <summary>
/// Starts the real API in memory and calls it over HTTP: the template for every
/// endpoint test that follows.
/// </summary>
public class HealthEndpointTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Health_is_ok_when_the_database_is_reachable()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_is_unavailable_when_the_database_is_unreachable()
    {
        // Port 1 has nothing listening, so the connection fails fast.
        await using var factory = new ApiFactory("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task The_api_refuses_to_start_without_a_connection_string()
    {
        await using var factory = new ApiFactory("");

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("'Budget' connection string", error.Message, StringComparison.Ordinal);
    }
}
