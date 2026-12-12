using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Api.Tests.Auth;

public class PairingEndpointTests(PostgresFixture postgres)
{
    private static readonly Uri Redeem = new("/pairing/redeem", UriKind.Relative);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_valid_code_returns_a_device_token_once()
    {
        var (memberId, code) = await IssueCodeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest(code, "Phone", "Android"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var body = await response.Content.ReadFromJsonAsync<RedeemPairingCodeResponse>(Ct);
        Assert.NotNull(body);
        Assert.Equal(memberId, body.MemberId);
        await using var db = postgres.CreateContext();
        var device = await db.Devices.SingleAsync(d => d.Id == body.DeviceId, Ct);
        Assert.Equal(DeviceTokens.Hash(body.DeviceToken), device.TokenHash);
        Assert.Equal(DevicePlatform.Android, device.Platform);
    }

    [Fact]
    public async Task An_invalid_code_gets_the_same_generic_answer()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest("ZZZZ-ZZZZ", "Phone", "web"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal(PairingEndpoints.InvalidCodeMessage, problem?.Title);
    }

    [Theory]
    [InlineData(null, "web", "deviceName")]
    [InlineData("   ", "web", "deviceName")]
    [InlineData("Phone", null, "platform")]
    [InlineData("Phone", "ios", "platform")]
    public async Task Missing_or_invalid_fields_are_rejected(string? deviceName, string? platform, string field)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest("K7QM-2XPF", deviceName, platform), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
        Assert.Contains(field, problem!.Errors.Keys);
    }

    [Fact]
    public async Task Device_names_are_limited_to_100_characters()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest("K7QM-2XPF", new string('x', 101), "web"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Too_many_attempts_from_one_client_are_throttled()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i <= RateLimiting.PairingAttemptsPerMinute; i++)
        {
            using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest("ZZZZ-ZZZZ", "Phone", "web"), Ct);
            statuses.Add(response.StatusCode);
        }

        Assert.All(statuses.Take(RateLimiting.PairingAttemptsPerMinute), s => Assert.Equal(HttpStatusCode.BadRequest, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    [Fact]
    public async Task The_api_refuses_to_start_without_a_valid_pairing_code_key()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, pairingCodeKey: "");

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("Auth:PairingCodeKey", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("android", DevicePlatform.Android)]
    [InlineData(" Web ", DevicePlatform.Web)]
    [InlineData("WEB", DevicePlatform.Web)]
    [InlineData("1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Platforms_are_parsed_by_name_only(string? value, DevicePlatform? expected) =>
        Assert.Equal(expected, PairingEndpoints.ParsePlatform(value));

    private async Task<(Guid MemberId, string Code)> IssueCodeAsync()
    {
        await using var db = postgres.CreateContext();
        var member = new Member { DisplayName = $"Endpoint member {Guid.NewGuid():N}" };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        var issued = await new PairingService(db, TestSettings.Hasher, TimeProvider.System).IssueAsync(member.Id, null, Ct);
        return (member.Id, issued.Code);
    }
}
