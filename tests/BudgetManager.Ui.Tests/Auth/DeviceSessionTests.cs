using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Ui.Auth;

namespace BudgetManager.Ui.Tests.Auth;

public class DeviceSessionTests : UiTestContext
{
    [Fact]
    public async Task The_access_token_comes_from_auth_js_each_time()
    {
        await Session.StartAsync();
        SignIn.SetResult(SignedIn("access-2")); // auth.js renewed it, or another tab did

        Assert.Equal("access-2", await Session.AccessTokenAsync());
    }

    [Fact]
    public async Task A_device_that_lost_its_pairing_has_no_access_token()
    {
        await Session.StartAsync();
        SignIn.SetResult(new AuthResult(401));

        Assert.Null(await Session.AccessTokenAsync());
        Assert.Equal(SessionState.SignedOut, Session.State);
    }

    [Fact]
    public async Task Without_the_server_there_is_no_access_token_but_the_app_stays()
    {
        await Session.StartAsync();
        SignIn.SetResult(new AuthResult(0));

        Assert.Null(await Session.AccessTokenAsync());
        Assert.Equal(SessionState.SignedIn, Session.State); // the screen stays; only its action fails
    }

    [Theory]
    [InlineData(401, true)]  // already signed out: nothing left to do
    [InlineData(0, false)]   // offline: it may still be signed in
    public async Task Signing_out_without_an_access_token(int signInStatus, bool done)
    {
        SignIn.SetResult(new AuthResult(signInStatus));
        await Session.StartAsync();

        Assert.Equal(done, await Session.SignOutAsync());
        Assert.Equal(0, Calls("signOut"));
    }

    [Fact]
    public async Task The_session_sends_its_access_token_to_the_api()
    {
        await Session.StartAsync();

        var me = Assert.Single(Api.Requests, r => r.RequestUri!.AbsolutePath == "/api/me");
        Assert.Equal("Bearer access-1", me.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Signing_in_when_the_server_cannot_be_reached_offers_to_retry()
    {
        Api.Unreachable("api/me");

        await Session.StartAsync();

        Assert.Equal(SessionState.Unavailable, Session.State);
    }

    [Fact]
    public async Task Disposing_stops_listening_to_other_tabs()
    {
        await Session.StartAsync();
        await Session.StartAsync(); // a second start doesn't listen twice

        await Session.DisposeAsync();

        Assert.Equal(1, Calls("subscribe"));
        var unsubscribe = Assert.Single(JSInterop.Invocations, i => i.Identifier == "unsubscribe");
        Assert.Equal(7, unsubscribe.Arguments[0]);
    }

    [Fact]
    public async Task Disposing_a_session_that_never_started_does_nothing()
    {
        await using var session = new DeviceSession(JSInterop.JSRuntime, new HttpClient(Api));

        await session.DisposeAsync();

        Assert.Equal(0, Calls("unsubscribe"));
    }

    [Fact]
    public void A_result_never_prints_its_body()
    {
        var result = SignedIn("secret-access-token");

        Assert.DoesNotContain("secret-access-token", result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void What_auth_js_returns_reads_as_a_result()
    {
        // The shapes auth.js builds, as Blazor reads them (web JSON: camelCase), and the server's body inside.
        const string json = """{"paired":true,"status":200,"body":"{\"accessToken\":\"a\",\"expiresAt\":\"2026-12-13T15:15:00.1234567+00:00\",\"deviceToken\":null}"}""";

        var result = JsonSerializer.Deserialize<AuthResult>(json, JsonSerializerOptions.Web)!;
        var token = JsonSerializer.Deserialize<TokenResponse>(result.Body!, ContractJson.Options)!;

        Assert.Equal((200, true), (result.Status, result.Paired));
        Assert.Equal(("a", new DateTimeOffset(2026, 12, 13, 15, 15, 0, TimeSpan.Zero).AddTicks(1234567)), (token.AccessToken, token.ExpiresAt));
        Assert.Equal(new AuthResult(0), JsonSerializer.Deserialize<AuthResult>("""{"status":0,"body":null}""", JsonSerializerOptions.Web));
    }
}
