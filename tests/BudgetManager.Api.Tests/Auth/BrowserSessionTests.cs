using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Api.Tests.Auth;

/// <summary>A browser's device token lives in an HttpOnly cookie, never in a response body (D15).</summary>
public class BrowserSessionTests(PostgresFixture postgres)
{
    private static readonly Uri Redeem = new("/api/pairing/redeem", UriKind.Relative);
    private static readonly Uri Token = new("/api/auth/token", UriKind.Relative);
    private static readonly Uri SignOut = new("/api/auth/sign-out", UriKind.Relative);
    private static readonly Uri Me = new("/api/me", UriKind.Relative);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_browser_gets_its_device_token_in_a_cookie_its_scripts_cannot_read()
    {
        var (memberId, code) = await IssueCodeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = Browser(factory);

        using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest(code, "Laptop", DevicePlatform.Web), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RedeemPairingCodeResponse>(ContractJson.Options, Ct);
        Assert.Equal((memberId, (string?)null), (body!.MemberId, body.DeviceToken));
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(DeviceCookie.Name + "=", cookie, StringComparison.Ordinal);
        Assert.Equal(
            ["httponly", "max-age=7776000", "path=/api/auth", "samesite=strict", "secure"],
            Attributes(cookie));
        await using var db = postgres.CreateContext();
        var device = await db.Devices.SingleAsync(d => d.Id == body.DeviceId, Ct);
        Assert.Equal(DeviceTokens.Hash(CookieValue(cookie)), device.TokenHash);
    }

    [Fact]
    public async Task The_android_app_still_gets_its_token_in_the_body_and_no_cookie()
    {
        var (_, code) = await IssueCodeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = Browser(factory);

        using var response = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest(code, "Phone", DevicePlatform.Android), ContractJson.Options, Ct);

        Assert.NotNull((await response.Content.ReadFromJsonAsync<RedeemPairingCodeResponse>(ContractJson.Options, Ct))!.DeviceToken);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task A_browser_signs_in_with_its_cookie_and_each_sign_in_renews_it()
    {
        var (_, code) = await IssueCodeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = Browser(factory);
        using var paired = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest(code, "Laptop", DevicePlatform.Web), ContractJson.Options, Ct);
        var first = CookieValue(paired.Headers.GetValues("Set-Cookie").Single());

        using var signIn = await client.PostAsJsonAsync(Token, new TokenRequest(null), ContractJson.Options, Ct);
        var session = await signIn.Content.ReadFromJsonAsync<TokenResponse>(ContractJson.Options, Ct);
        var second = CookieValue(signIn.Headers.GetValues("Set-Cookie").Single());
        using var again = await client.PostAsJsonAsync(Token, new TokenRequest(null), ContractJson.Options, Ct);
        using var me = await GetAsync(client, Me, session!.AccessToken);

        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Null(session.DeviceToken);
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode); // the renewed cookie was sent back and worked
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task A_bad_cookie_gets_401_and_is_deleted()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, Token) { Content = JsonContent.Create(new TokenRequest(null), options: ContractJson.Options) };
        request.Headers.Add("Cookie", $"{DeviceCookie.Name}=abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_01234");

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var deleted = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(DeviceCookie.Name + "=;", deleted, StringComparison.Ordinal);
        Assert.Contains("expires=Thu, 01 Jan 1970", deleted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_form_posted_from_another_site_cannot_use_the_cookie()
    {
        // SameSite=Strict keeps the browser from sending the cookie from another site; on top of that, sign-in
        // reads only a JSON body, which a plain HTML form can't send. A form matches no endpoint, so it gets the
        // unknown-/api 404 (D28).
        var (_, code) = await IssueCodeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = Browser(factory);
        using var paired = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest(code, "Laptop", DevicePlatform.Web), ContractJson.Options, Ct);

        using var form = await client.PostAsync(Token, new FormUrlEncodedContent([]), Ct);
        using var signIn = await client.PostAsJsonAsync(Token, new TokenRequest(null), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.NotFound, form.StatusCode);
        Assert.False(form.Headers.Contains("Set-Cookie")); // nothing rotated
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
    }

    [Fact]
    public async Task Signing_out_revokes_the_device_and_deletes_the_cookie()
    {
        var (_, code) = await IssueCodeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = Browser(factory);
        using var paired = await client.PostAsJsonAsync(Redeem, new RedeemPairingCodeRequest(code, "Laptop", DevicePlatform.Web), ContractJson.Options, Ct);
        var deviceId = (await paired.Content.ReadFromJsonAsync<RedeemPairingCodeResponse>(ContractJson.Options, Ct))!.DeviceId;
        using var signIn = await client.PostAsJsonAsync(Token, new TokenRequest(null), ContractJson.Options, Ct);
        var accessToken = (await signIn.Content.ReadFromJsonAsync<TokenResponse>(ContractJson.Options, Ct))!.AccessToken;

        using var signOut = await PostAsync(client, SignOut, accessToken);
        using var me = await GetAsync(client, Me, accessToken);
        using var after = await client.PostAsJsonAsync(Token, new TokenRequest(null), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);
        Assert.StartsWith(DeviceCookie.Name + "=;", signOut.Headers.GetValues("Set-Cookie").Single(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);    // its access token stopped working at once
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode); // and it can't sign in again
        await using var db = postgres.CreateContext();
        Assert.Equal(RevocationReason.SignedOut, (await db.Devices.SingleAsync(d => d.Id == deviceId, Ct)).RevokedReason);
    }

    [Fact]
    public async Task Signing_out_needs_the_device_access_token()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = Browser(factory);

        using var response = await client.PostAsync(SignOut, null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>A client that keeps cookies, over HTTPS (browsers send a Secure cookie only there).</summary>
    private static HttpClient Browser(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

    private static string[] Attributes(string setCookie) =>
        [.. setCookie.Split(';').Skip(1).Select(a => a.Trim().ToLowerInvariant()).Order(StringComparer.Ordinal)];

    private static string CookieValue(string setCookie) => setCookie.Split(';')[0][(DeviceCookie.Name.Length + 1)..];

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, Uri uri, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request, Ct);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Uri uri, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request, Ct);
    }

    private async Task<(Guid MemberId, string Code)> IssueCodeAsync()
    {
        await using var db = postgres.CreateContext();
        var member = new Member { DisplayName = $"Browser member {Guid.NewGuid():N}" };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        var issued = await new PairingService(db, TestSettings.Hasher, TimeProvider.System).IssueAsync(member.Id, null, Ct);
        return (member.Id, issued.Code);
    }
}
