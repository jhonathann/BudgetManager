using System.Net;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;

namespace BudgetManager.Ui.Tests.Auth;

public class DeviceSessionTests : UiTestContext
{
    [Fact]
    public async Task A_fresh_access_token_is_reused_and_an_old_one_renewed()
    {
        await Session.StartAsync();
        var signIns = SignInCount();

        Assert.Equal("access-1", await Session.AccessTokenAsync());
        Assert.Equal(signIns, SignInCount()); // still fresh: no sign-in

        Clock.Advance(TimeSpan.FromMinutes(14.5)); // under a minute left
        SignIn.SetResult(SignedIn("access-2"));

        Assert.Equal("access-2", await Session.AccessTokenAsync());
        Assert.Equal(signIns + 1, SignInCount());
    }

    [Fact]
    public async Task A_device_that_lost_its_pairing_has_no_access_token()
    {
        await Session.StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(20));
        SignIn.SetResult(new SignInResult(401));

        Assert.Null(await Session.AccessTokenAsync());
        Assert.Equal(SessionState.SignedOut, Session.State);
    }

    [Fact]
    public async Task Signing_out_renews_an_expired_access_token_first()
    {
        await Session.StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(20));
        SignIn.SetResult(SignedIn("access-2"));
        Auth.Setup<int>("signOut", i => (string)i.Arguments[0]! == "access-2").SetResult(204);

        Assert.True(await Session.SignOutAsync());
        Assert.Equal(SessionState.SignedOut, Session.State);
    }

    [Theory]
    [InlineData(401, true)]  // already signed out: nothing left to do
    [InlineData(0, false)]   // offline: it may still be signed in
    public async Task Signing_out_without_an_access_token(int signInStatus, bool done)
    {
        SignIn.SetResult(new SignInResult(signInStatus));
        await Session.StartAsync();

        Assert.Equal(done, await Session.SignOutAsync());
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "signOut");
    }

    [Fact]
    public async Task The_admin_check_counts_nothing_when_the_member_list_cannot_be_read()
    {
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        await Session.StartAsync();
        Api.Unreachable("api/members");

        Assert.False(await Session.IsLastAdminDeviceAsync());
    }

    [Fact]
    public async Task Before_signing_in_nobody_is_the_last_admin() =>
        Assert.False(await Session.IsLastAdminDeviceAsync());

    [Fact]
    public async Task Signing_in_when_the_server_cannot_be_reached_is_offline()
    {
        Api.Unreachable("api/me");

        await Session.StartAsync();

        Assert.Equal(SessionState.Offline, Session.State);
    }

    [Fact]
    public async Task The_session_sends_its_access_token_to_the_api()
    {
        await Session.StartAsync();

        var me = Assert.Single(Api.Requests, r => r.RequestUri!.AbsolutePath == "/api/me");
        Assert.Equal("Bearer access-1", me.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Disposing_releases_the_script()
    {
        await Session.StartAsync();

        await Session.DisposeAsync();
        await new DeviceSession(JSInterop.JSRuntime, new HttpClient(Api), Clock).DisposeAsync(); // never started
    }

    private int SignInCount() => JSInterop.Invocations.Count(i => i.Identifier == "signIn");
}
