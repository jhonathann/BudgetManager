using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BudgetManager.Api.Tests.Auth;

public class SessionEndpointTests(PostgresFixture postgres)
{
    private static readonly Uri Token = new("/auth/token", UriKind.Relative);
    private static readonly Uri Me = new("/me", UriKind.Relative);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_device_signs_in_and_reaches_a_protected_endpoint()
    {
        var device = await PairDeviceAsync(MemberRole.Admin);
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var signIn = await client.PostAsJsonAsync(Token, new TokenRequest(device.Token), Ct);
        var session = await signIn.Content.ReadFromJsonAsync<TokenResponse>(Ct);
        using var me = await GetMeAsync(client, session!.AccessToken);

        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Equal("no-store", signIn.Headers.CacheControl?.ToString());
        Assert.NotEqual(device.Token, session.DeviceToken);
        Assert.InRange(session.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(16));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<MeResponse>(Ct);
        Assert.Equal(new MeResponse(device.MemberId, device.Name, "admin", device.DeviceId), body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("never-issued-token")]
    public async Task An_invalid_device_token_gets_401(string? token)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Token, new TokenRequest(token), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(SessionEndpoints.InvalidTokenMessage, (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct))?.Title);
    }

    [Fact]
    public async Task Protected_endpoints_require_an_access_token()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Me, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiJ4In0.")] // unsigned ("alg": "none")
    public async Task Garbage_and_unsigned_tokens_are_rejected(string accessToken)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await GetMeAsync(client, accessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_rejected()
    {
        var device = await PairDeviceAsync();
        var foreign = new AccessTokens(new SymmetricSecurityKey(new byte[32]), TimeProvider.System).Issue(Session(device));
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await GetMeAsync(client, foreign.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_expired_access_token_is_rejected()
    {
        var device = await PairDeviceAsync();
        var anHourAgo = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-1));
        var expired = new AccessTokens(TestKey(), anHourAgo).Issue(Session(device));
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await GetMeAsync(client, expired.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Revoking_a_device_takes_effect_immediately()
    {
        var device = await PairDeviceAsync();
        var valid = new AccessTokens(TestKey(), TimeProvider.System).Issue(Session(device));
        await using (var db = postgres.CreateContext())
        {
            await db.Devices.Where(d => d.Id == device.DeviceId).ExecuteUpdateAsync(set => set.SetProperty(d => d.RevokedAt, DateTimeOffset.UtcNow), Ct);
        }

        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        using var response = await GetMeAsync(client, valid.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Deactivating_a_member_takes_effect_immediately()
    {
        var device = await PairDeviceAsync();
        var valid = new AccessTokens(TestKey(), TimeProvider.System).Issue(Session(device));
        await using (var db = postgres.CreateContext())
        {
            await db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, DateTimeOffset.UtcNow), Ct);
        }

        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        using var response = await GetMeAsync(client, valid.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_correctly_signed_token_without_a_device_is_rejected()
    {
        var device = await PairDeviceAsync();
        var noDevice = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AccessTokens.Issuer,
            Audience = AccessTokens.Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = new Dictionary<string, object> { [AccessTokens.MemberIdClaim] = device.MemberId.ToString() },
            SigningCredentials = new SigningCredentials(TestKey(), SecurityAlgorithms.HmacSha256),
        });
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await GetMeAsync(client, noDevice);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Too_many_sign_ins_from_one_client_are_throttled()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var last = HttpStatusCode.OK;

        for (var i = 0; i <= RateLimiting.TokenRequestsPerMinute; i++)
        {
            using var response = await client.PostAsJsonAsync(Token, new TokenRequest("never-issued-token"), Ct);
            last = response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task The_api_refuses_to_start_without_a_valid_access_token_key()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, accessTokenKey: "");

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains(Authentication.AccessTokenKeySetting, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Issuing_requires_a_session() =>
        Assert.Throws<ArgumentNullException>(() => new AccessTokens(TestKey(), TimeProvider.System).Issue(null!));

    private static SymmetricSecurityKey TestKey() => new(Convert.FromBase64String(TestSettings.AccessTokenKey));

    private static DeviceSession Session((Guid DeviceId, Guid MemberId, string Name, string Token) device) =>
        new(device.DeviceId, device.MemberId, MemberRole.Member, device.Token);

    private static Task<HttpResponseMessage> GetMeAsync(HttpClient client, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Me);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request, Ct);
    }

    private async Task<(Guid DeviceId, Guid MemberId, string Name, string Token)> PairDeviceAsync(MemberRole role = MemberRole.Member)
    {
        await using var db = postgres.CreateContext();
        var member = new Member { DisplayName = $"Session member {Guid.NewGuid():N}", Role = role };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        var pairing = new PairingService(db, TestSettings.Hasher, TimeProvider.System);
        var issued = await pairing.IssueAsync(member.Id, null, Ct);
        var paired = await pairing.RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct);
        return (paired!.DeviceId, member.Id, member.DisplayName, paired.DeviceToken);
    }
}
