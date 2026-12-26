using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Auth;

public class DeviceSessionTests : UiTestContext
{
    [Fact]
    public void Before_signing_in_nobody_counts_as_an_admin()
    {
        Assert.Null(Session.Me);
        Assert.False(Session.IsAdmin); // so the admin-only screens stay out of the menus
    }

    [Fact]
    public async Task The_access_token_comes_from_auth_js_each_time()
    {
        await Session.StartAsync();
        SignIn.SetResult(SignedIn("access-2")); // auth.js renewed it, or another tab did

        Assert.Equal("access-2", await Session.AccessTokenAsync());
    }

    [Fact]
    public async Task A_token_with_another_role_reloads_who_is_signed_in()
    {
        await Session.StartAsync();
        var changes = 0;
        Session.Changed += () => changes++;
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        var token = Jwt("""{"sub":"x","role":"admin"}""");
        SignIn.SetResult(SignedIn(token)); // the member was made an admin: the old token was refused, this is the new one

        Assert.Equal(token, await Session.AccessTokenAsync());

        Assert.True(Session.IsAdmin);
        Assert.Equal(1, changes);
        Assert.Equal($"Bearer {token}", Api.To("api/me").Last().Headers.Authorization!.ToString());
    }

    [Theory]
    [InlineData("""{"role":"member"}""")] // the role shown already
    [InlineData("""{"role":"owner"}""")]  // a role this app doesn't know
    [InlineData("""{"sub":"x"}""")]
    [InlineData("null")]
    public async Task A_token_without_another_role_reloads_nothing(string payload)
    {
        await Session.StartAsync();
        SignIn.SetResult(SignedIn(Jwt(payload)));

        await Session.AccessTokenAsync();

        Assert.Single(Api.To("api/me"));
        Assert.False(Session.IsAdmin);
    }

    [Fact]
    public async Task A_token_that_is_not_readable_reloads_nothing()
    {
        await Session.StartAsync();
        SignIn.SetResult(SignedIn("header.not*base64.signature"));

        await Session.AccessTokenAsync();

        Assert.Single(Api.To("api/me"));
    }

    [Fact]
    public async Task A_role_reload_that_fails_keeps_what_was_shown()
    {
        await Session.StartAsync();
        Api.Unreachable("api/me");
        SignIn.SetResult(SignedIn(Jwt("""{"role":"admin"}""")));

        await Session.AccessTokenAsync();

        Assert.Equal((SessionState.SignedIn, false), (Session.State, Session.IsAdmin)); // the next new token tries again
    }

    [Fact]
    public async Task A_role_reload_whose_window_closed_meanwhile_keeps_what_was_shown()
    {
        // #142: Back disposes a closed window's services, its HttpClient too, while a send may be signing in.
        await Session.StartAsync();
        Services.GetRequiredService<HttpClient>().Dispose();
        SignIn.SetResult(SignedIn(Jwt("""{"role":"admin"}""")));

        await Session.AccessTokenAsync(); // no answer, not a crash: what was being sent is kept

        Assert.Equal((SessionState.SignedIn, false), (Session.State, Session.IsAdmin));
    }

    [Fact]
    public async Task A_role_reload_does_not_undo_a_sign_out_meanwhile()
    {
        await Session.StartAsync();
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        var release = Api.Hold("api/me");
        SignIn.SetResult(SignedIn(Jwt("""{"role":"admin"}""")));

        var pending = Session.AccessTokenAsync();
        Session.SignedOutElsewhere();
        release.SetResult();
        await pending;

        Assert.Equal(SessionState.SignedOut, Session.State);
        Assert.Null(Session.Me);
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
    public async Task A_subscription_that_fails_lets_go_of_the_session()
    {
        Auth.Setup<int>("subscribe", _ => true).SetException(new JSException("blocked"));

        await Assert.ThrowsAsync<JSException>(Session.StartAsync);

        var handed = (DotNetObjectReference<DeviceSession>)JSInterop.Invocations.Last(i => i.Identifier == "subscribe").Arguments[0]!;
        Assert.Throws<ObjectDisposedException>(() => handed.Value); // released, not left with the script
    }

    [Fact]
    public async Task Disposing_a_session_that_never_started_does_nothing()
    {
        await using var session = new DeviceSession(new BrowserTransport(JSInterop.JSRuntime), new HttpClient(Api), Memory);

        await session.DisposeAsync();

        Assert.Equal(0, Calls("unsubscribe"));
    }

    [Theory]
    [InlineData(false, false, false)] // the app can't read its token: not signed out, so it isn't counted as done
    [InlineData(true, false, true)] // the server refused it: no longer paired, done
    [InlineData(false, true, false)] // the same, after a sign-out refused for a stale token
    [InlineData(true, true, true)]
    public async Task A_sign_out_whose_token_is_refused_is_done_only_when_the_server_refused_the_device(bool refused, bool afterStaleToken, bool done)
    {
        var transport = new ScriptedTransport(SignedIn("access-1"));
        Api.Answer("api/me", Member);
        await using var session = new DeviceSession(transport, new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") }, Memory);
        await session.StartAsync();
        var noLongerSignedIn = new AuthResult(401, Refused: refused);
        if (afterStaleToken)
        {
            transport.Answers.Enqueue(SignedIn("access-1")); // the sign-out's token, refused: a fresh one is asked for
        }

        transport.Answers.Enqueue(noLongerSignedIn);

        Assert.Equal(done, await session.SignOutAsync());
        Assert.Equal(SessionState.SignedOut, session.State);
    }

    [Fact]
    public async Task A_sign_out_refused_for_a_stale_token_whose_fresh_sign_in_gets_no_answer_is_not_done()
    {
        var transport = new ScriptedTransport(SignedIn("access-1"));
        Api.Answer("api/me", Member);
        await using var session = new DeviceSession(transport, new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") }, Memory);
        await session.StartAsync();
        transport.Answers.Enqueue(SignedIn("access-1"));
        transport.Answers.Enqueue(new AuthResult(0)); // the fresh one: no answer

        Assert.False(await session.SignOutAsync());
        Assert.Equal(SessionState.SignedIn, session.State);
    }

    // A transport that answers sign-ins in turn (then the last again), and every sign-out with a refusal.
    private sealed class ScriptedTransport(AuthResult first) : ISessionTransport
    {
        private AuthResult _last = first;

        public Queue<AuthResult> Answers { get; } = new();

        public DevicePlatform Platform => DevicePlatform.Android;

        public Task<AuthResult> SignInAsync() => Task.FromResult(_last = Answers.TryDequeue(out var next) ? next : _last);

        public Task<AuthResult> PairAsync(string requestJson) => SignInAsync();

        public Task ForgetAsync() => Task.CompletedTask;

        public Task<int> SignOutAsync(string accessToken) => Task.FromResult(401);

        public Task<IAsyncDisposable?> SubscribeAsync(DeviceSession session) => Task.FromResult<IAsyncDisposable?>(null);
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
