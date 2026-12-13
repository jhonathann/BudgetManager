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
    public async Task The_proxy_address_as_Kestrel_sees_it_in_the_container_is_trusted()
    {
        // Kestrel listens on a dual-mode IPv6 socket, so Caddy's IPv4 address arrives mapped (::ffff:…).
        var http = await ThroughMiddlewareAsync(from: "::ffff:172.30.0.5", forwardedFor: "203.0.113.7");

        Assert.Equal("203.0.113.7", RateLimiting.PartitionKey(http));
    }

    [Fact]
    public async Task Forwarded_IPv6_clients_are_grouped_by_their_64_block()
    {
        var http = await ThroughMiddlewareAsync(from: "172.30.0.5", forwardedFor: "2001:db8:1:2::7");

        Assert.Equal("2001:db8:1:2::/64", RateLimiting.PartitionKey(http));
    }

    [Fact]
    public async Task Only_the_hop_the_proxy_added_counts()
    {
        // Caddy replaces a client's X-Forwarded-For, so this shouldn't reach the API. If an earlier entry ever
        // got through (a trusted proxy or CDN added in front, D26), only the last hop counts, and a made-up
        // address per attempt still doesn't buy a new rate limit.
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

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Anywhere_but_development_refuses_to_start_without_the_proxy_network(string environment)
    {
        using var factory = Factory(environment, network: null);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains(ReverseProxy.NetworkSetting, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("10.0.0.0/7")]
    [InlineData("::/0")]
    [InlineData("fd00::/15")]
    public void A_network_wide_enough_to_trust_everyone_is_refused(string network)
    {
        using var factory = Factory("Production", network);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("too wide", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Through_the_app_each_forwarded_client_gets_its_own_rate_limit()
    {
        // The whole pipeline: the middleware is registered, configured, and runs before the rate limiter.
        using var factory = Factory("Production", network: "172.30.0.0/24");

        for (var i = 0; i < RateLimiting.PairingAttemptsPerMinute; i++)
        {
            Assert.NotEqual(StatusCodes.Status429TooManyRequests, await RedeemAsync(factory, from: "172.30.0.5", forwardedFor: "203.0.113.50"));
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, await RedeemAsync(factory, from: "172.30.0.5", forwardedFor: "203.0.113.50"));
        Assert.NotEqual(StatusCodes.Status429TooManyRequests, await RedeemAsync(factory, from: "172.30.0.5", forwardedFor: "203.0.113.51"));
    }

    [Fact]
    public async Task Through_the_app_a_client_outside_the_proxy_network_cannot_pick_its_address()
    {
        using var factory = Factory("Production", network: "172.30.0.0/24");

        for (var i = 0; i < RateLimiting.PairingAttemptsPerMinute; i++)
        {
            Assert.NotEqual(StatusCodes.Status429TooManyRequests, await RedeemAsync(factory, from: "198.51.100.9", forwardedFor: $"203.0.113.{60 + i}"));
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, await RedeemAsync(factory, from: "198.51.100.9", forwardedFor: "203.0.113.99"));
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
    public async Task Development_runs_without_a_proxy_and_ignores_the_header()
    {
        using var factory = Factory("Development", network: null);

        for (var i = 0; i < RateLimiting.PairingAttemptsPerMinute; i++)
        {
            await RedeemAsync(factory, from: "198.51.100.9", forwardedFor: $"203.0.113.{60 + i}");
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, await RedeemAsync(factory, from: "198.51.100.9", forwardedFor: "203.0.113.99"));
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Factory(string environment, string? network) =>
        new ApiFactory(postgres.ConnectionString).WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting(ReverseProxy.NetworkSetting, network ?? "");
        });

    /// <summary>A pairing attempt (with a code that doesn't exist) as it reaches the API from <paramref name="from"/>.</summary>
    private static async Task<int> RedeemAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory, string from, string forwardedFor)
    {
        var body = """{"code":"ZZZZ-ZZZZ","deviceName":"Phone","platform":"web"}"""u8.ToArray();
        var http = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(from);
            context.Request.Method = HttpMethods.Post;
            context.Request.Path = "/api/pairing/redeem";
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(body);
        }, Ct);
        return http.Response.StatusCode;
    }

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
