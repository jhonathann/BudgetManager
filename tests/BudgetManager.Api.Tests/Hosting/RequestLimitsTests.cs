using System.Net;
using BudgetManager.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BudgetManager.Api.Tests.Hosting;

/// <summary>Request bodies are limited to 64 KB (security baseline, #20).</summary>
public class RequestLimitsTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_body_over_64_KB_is_refused_before_it_is_read()
    {
        // Pairing is anonymous: without the limit, anyone could make the server parse 30 MB bodies.
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        using var big = new StringContent(new string(' ', (int)RequestLimits.MaxBodyBytes + 1), System.Text.Encoding.UTF8, "application/json");
        using var small = new StringContent(new string(' ', (int)RequestLimits.MaxBodyBytes - 2) + "{}", System.Text.Encoding.UTF8, "application/json");

        using var refused = await client.PostAsync(new Uri("/api/pairing/redeem", UriKind.Relative), big, Ct);
        using var read = await client.PostAsync(new Uri("/api/pairing/redeem", UriKind.Relative), small, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        Assert.Equal("application/problem+json", refused.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", refused.Headers.CacheControl!.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, read.StatusCode); // read, then refused for what it says (no platform)
    }

    [Fact]
    public async Task Kestrel_enforces_the_same_limit_on_any_body()
    {
        // The in-memory test server doesn't run Kestrel, so its setting is checked directly: it also covers bodies
        // that don't say their size up front (chunked).
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseBodyLimit();
        await using var app = builder.Build();

        Assert.Equal(RequestLimits.MaxBodyBytes, app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits.MaxRequestBodySize);
    }
}
