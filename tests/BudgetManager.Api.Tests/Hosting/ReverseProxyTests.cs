using System.Net;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using IPNetwork = System.Net.IPNetwork;

namespace BudgetManager.Api.Tests.Hosting;

public class ReverseProxyTests(PostgresFixture postgres)
{
    private static readonly IPNetwork Caddy = IPNetwork.Parse("172.30.0.0/24");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_client_address_comes_from_the_proxy_header()
    {
        var http = await ThroughMiddlewareAsync(from: "172.30.0.5", forwardedFor: "203.0.113.7");

        Assert.Equal(IPAddress.Parse("203.0.113.7"), http.Connection.RemoteIpAddress);
        Assert.Equal("203.0.113.7", RateLimiting.PartitionKey(http));
    }

    [Fact]
    public async Task A_header_from_anyone_else_is_ignored()
    {
        // A client reaching the API directly (not through Caddy) can't choose its address.
        var http = await ThroughMiddlewareAsync(from: "198.51.100.9", forwardedFor: "203.0.113.7");

        Assert.Equal("198.51.100.9", RateLimiting.PartitionKey(http));
    }

    [Fact]
    public async Task Only_the_hop_the_proxy_added_counts()
    {
        // The client sent its own X-Forwarded-For before Caddy appended the real address: only Caddy's entry
        // is used, so a new made-up address per attempt doesn't buy a new rate limit.
        var first = await ThroughMiddlewareAsync(from: "172.30.0.5", forwardedFor: "10.1.2.3, 203.0.113.7");
        var second = await ThroughMiddlewareAsync(from: "172.30.0.5", forwardedFor: "10.9.9.9, 203.0.113.7");

        Assert.Equal("203.0.113.7", RateLimiting.PartitionKey(first));
        Assert.Equal(RateLimiting.PartitionKey(first), RateLimiting.PartitionKey(second));
    }

    [Fact]
    public async Task The_scheme_comes_from_the_proxy_too()
    {
        var http = await ThroughMiddlewareAsync(from: "172.30.0.5", forwardedFor: "203.0.113.7", forwardedProto: "https");

        Assert.Equal("https", http.Request.Scheme);
    }

    [Fact]
    public void Production_refuses_to_start_without_the_proxy_network()
    {
        using var factory = Factory("Production", network: null);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains(ReverseProxy.NetworkSetting, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_network_that_is_not_CIDR_is_refused()
    {
        using var factory = Factory("Production", network: "caddy");

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("CIDR", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Production_starts_with_the_proxy_network()
    {
        using var factory = Factory("Production", network: "172.30.0.0/24");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Development_runs_without_a_proxy()
    {
        using var factory = Factory("Development", network: null);
        using var client = factory.CreateClient(); // no exception
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Factory(string environment, string? network) =>
        new ApiFactory(postgres.ConnectionString).WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting(ReverseProxy.NetworkSetting, network ?? "");
        });

    private static async Task<HttpContext> ThroughMiddlewareAsync(string from, string forwardedFor, string? forwardedProto = null)
    {
        var options = new ForwardedHeadersOptions();
        ReverseProxy.Configure(options, Caddy);
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(from);
        http.Request.Headers["X-Forwarded-For"] = forwardedFor;
        if (forwardedProto is not null)
        {
            http.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
        }

        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
        await middleware.Invoke(http);
        return http;
    }
}
