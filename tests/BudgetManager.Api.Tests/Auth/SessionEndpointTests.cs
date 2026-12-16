using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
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
    private static readonly Uri Token = new("/api/auth/token", UriKind.Relative);
    private static readonly Uri Me = new("/api/me", UriKind.Relative);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_device_signs_in_and_reaches_a_protected_endpoint()
    {
        var device = await PairDeviceAsync(MemberRole.Admin);
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var signIn = await client.PostAsJsonAsync(Token, new TokenRequest(device.Token), ContractJson.Options, Ct);
        var session = await signIn.Content.ReadFromJsonAsync<TokenResponse>(ContractJson.Options, Ct);
        using var me = await GetMeAsync(client, session!.AccessToken);

        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Equal("no-store", signIn.Headers.CacheControl?.ToString());
        Assert.NotEqual(device.Token, session.DeviceToken);
        Assert.False(signIn.Headers.Contains("Set-Cookie")); // a token sent in the body comes back in the body
        Assert.InRange(session.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(16));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<MeResponse>(ContractJson.Options, Ct);
        Assert.Equal(new MeResponse(device.MemberId, device.Name, MemberRole.Admin, device.DeviceId), body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-device-token")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_01234")] // well-formed, never issued
    public async Task An_invalid_device_token_gets_401(string? token)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Token, new TokenRequest(token), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(SessionEndpoints.InvalidTokenMessage, (await response.Content.ReadFromJsonAsync<ProblemDetails>(ContractJson.Options, Ct))?.Title);
    }

    [Fact]
    public async Task Signing_out_needs_the_device_access_token()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(new Uri("/api/auth/sign-out", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_require_an_access_token()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Me, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Garbage_is_not_an_access_token()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await GetMeAsync(client, "not-a-jwt");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unsigned_token_is_rejected_even_with_valid_claims()
    {
        var device = await PairDeviceAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var claims = ValidClaims(device);

        using var signed = await GetMeAsync(client, SignedToken(claims, TestKey()));
        using var unsigned = await GetMeAsync(client, UnsignedToken(claims));

        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);       // the claims themselves are fine...
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode); // ...but "alg": "none" is refused
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_rejected()
    {
        var device = await PairDeviceAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var claims = ValidClaims(device);

        using var ours = await GetMeAsync(client, SignedToken(claims, TestKey()));
        using var foreign = await GetMeAsync(client, SignedToken(claims, new SymmetricSecurityKey(new byte[32])));

        Assert.Equal(HttpStatusCode.OK, ours.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, foreign.StatusCode);
    }

    [Fact]
    public async Task An_expired_access_token_is_rejected()
    {
        var device = await PairDeviceAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var current = await GetMeAsync(client, new AccessTokens(TestKey(), TimeProvider.System).Issue(Session(device)).Token);
        using var expired = await GetMeAsync(client, new AccessTokens(TestKey(), new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-1))).Issue(Session(device)).Token);

        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task Revoking_a_device_takes_effect_immediately()
    {
        var device = await PairDeviceAsync();
        var token = new AccessTokens(TestKey(), TimeProvider.System).Issue(Session(device)).Token;
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        using var before = await GetMeAsync(client, token);

        await using (var db = postgres.CreateContext())
        {
            await db.Devices.Where(d => d.Id == device.DeviceId).ExecuteUpdateAsync(set => set.SetProperty(d => d.RevokedAt, DateTimeOffset.UtcNow).SetProperty(d => d.RevokedReason, RevocationReason.Admin), Ct);
        }

        using var after = await GetMeAsync(client, token);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task Deactivating_a_member_takes_effect_immediately()
    {
        var device = await PairDeviceAsync();
        var token = new AccessTokens(TestKey(), TimeProvider.System).Issue(Session(device)).Token;
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        using var before = await GetMeAsync(client, token);

        await using (var db = postgres.CreateContext())
        {
            await db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, DateTimeOffset.UtcNow), Ct);
        }

        using var after = await GetMeAsync(client, token);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task A_correctly_signed_token_without_a_device_is_rejected()
    {
        var device = await PairDeviceAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var withDevice = ValidClaims(device);
        var withoutDevice = new Dictionary<string, object>(withDevice);
        withoutDevice.Remove(AccessTokens.DeviceIdClaim);

        using var accepted = await GetMeAsync(client, SignedToken(withDevice, TestKey()));
        using var rejected = await GetMeAsync(client, SignedToken(withoutDevice, TestKey()));

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    [Theory]
    [InlineData("owner")] // a role this API doesn't know
    [InlineData(null)]    // no role at all
    public async Task A_correctly_signed_token_without_a_known_role_is_rejected(string? role)
    {
        var device = await PairDeviceAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var claims = ValidClaims(device);
        claims.Remove(AccessTokens.RoleClaim);
        if (role is not null)
        {
            claims[AccessTokens.RoleClaim] = role;
        }

        using var rejected = await GetMeAsync(client, SignedToken(claims, TestKey()));

        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    [Fact]
    public async Task Too_many_sign_ins_from_one_client_are_throttled()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();
        var last = HttpStatusCode.OK;

        for (var i = 0; i <= RateLimiting.TokenRequestsPerMinute; i++)
        {
            using var response = await client.PostAsJsonAsync(Token, new TokenRequest("not-a-device-token"), ContractJson.Options, Ct);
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

    private static Dictionary<string, object> ValidClaims((Guid DeviceId, Guid MemberId, string Name, string Token) device) => new()
    {
        [AccessTokens.MemberIdClaim] = device.MemberId.ToString(),
        [AccessTokens.DeviceIdClaim] = device.DeviceId.ToString(),
        [AccessTokens.RoleClaim] = "member",
    };

    private static string SignedToken(Dictionary<string, object> claims, SymmetricSecurityKey key) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AccessTokens.Issuer,
            Audience = AccessTokens.Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });

    /// <summary>The same claims, with "alg": "none" and no signature.</summary>
    private static string UnsignedToken(Dictionary<string, object> claims) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AccessTokens.Issuer,
            Audience = AccessTokens.Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
        });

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
