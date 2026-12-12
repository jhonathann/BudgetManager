using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BudgetManager.Api.Tests;

/// <summary>
/// Starts the real API in memory and calls it over HTTP: the template for every
/// endpoint test that follows.
/// </summary>
public class HealthEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Health_endpoint_returns_200()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
