using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Auth;

/// <summary>
/// A device that can't reach the server opens as the member it remembers (D6, #110 part 3): remembered on each sign-in,
/// forgotten on signing out, and confirmed (or signed out) by the next sign-in that reaches the server.
/// </summary>
public sealed class RememberedSessionTests : UiTestContext
{
    private static readonly AuthResult NoAnswer = new(0);

    private void Remember(MeResponse member) =>
        Memory.Texts[DeviceSession.MemberMemory] = JsonSerializer.Serialize(member, ContractJson.Options);

    private MeResponse? RememberedMember() =>
        Memory.Texts.TryGetValue(DeviceSession.MemberMemory, out var text) ? JsonSerializer.Deserialize<MeResponse>(text, ContractJson.Options) : null;

    [Fact]
    public async Task Signing_in_remembers_who()
    {
        await Session.StartAsync();

        Assert.Equal(Member, RememberedMember());
        Assert.False(Session.Unconfirmed);
    }

    [Theory]
    [InlineData(0)] // no answer
    [InlineData(500)] // the server failed
    public async Task A_device_that_cant_sign_in_opens_as_the_member_it_remembers(int status)
    {
        Remember(Member);
        SignIn.SetResult(new AuthResult(status));

        await Session.StartAsync();

        Assert.Equal(SessionState.SignedIn, Session.State);
        Assert.True(Session.Unconfirmed);
        Assert.Equal(Member, Session.Me);
        Assert.Empty(Api.To("api/me"));
    }

    [Fact]
    public async Task One_that_signs_in_but_cant_learn_who_opens_as_the_member_it_remembers_too()
    {
        Remember(Member);
        Api.Unreachable("api/me");

        await Session.StartAsync();

        Assert.True(Session.Unconfirmed);
        Assert.Equal(Member, Session.Me);
    }

    [Fact]
    public async Task The_member_is_kept_in_a_pinned_shape()
    {
        await Session.StartAsync();

        Assert.Equal(
            $$"""{"memberId":"{{Member.MemberId}}","displayName":"Ana","role":"member","deviceId":"{{Member.DeviceId}}"}""",
            Memory.Texts[DeviceSession.MemberMemory]); // what an older app wrote must read back after an update
    }

    [Fact]
    public async Task Learning_who_signed_in_taking_too_long_counts_as_no_answer()
    {
        Remember(Member);
        Api.TimesOut("api/me");

        await Session.StartAsync(); // doesn't throw

        Assert.True(Session.Unconfirmed);
    }

    [Theory]
    [InlineData(null)] // nothing remembered
    [InlineData("{not json")] // not something this app wrote
    [InlineData("{}")] // not a whole member
    [InlineData("""{"memberId":"0195f3a0-0000-7000-8000-000000000001","displayName":" ","role":"member","deviceId":"0195f3a0-0000-7000-8000-000000000002"}""")]
    [InlineData("""{"memberId":"0195f3a0-0000-7000-8000-000000000001","displayName":"Ana","role":"member","deviceId":"00000000-0000-0000-0000-000000000000"}""")]
    [InlineData("""{"memberId":"00000000-0000-0000-0000-000000000000","displayName":"Ana","role":"member","deviceId":"0195f3a0-0000-7000-8000-000000000002"}""")]
    [InlineData("""{"memberId":"0195f3a0-0000-7000-8000-000000000001","displayName":"Ana","role":7,"deviceId":"0195f3a0-0000-7000-8000-000000000002"}""")]
    [InlineData("""{"memberId":"0195f3a0-0000-7000-8000-000000000001","displayName":"Ana","deviceId":"0195f3a0-0000-7000-8000-000000000002"}""")] // no role: not admin
    [InlineData("""{"memberId":"0195f3a0-0000-7000-8000-000000000001","displayName":null,"role":"member","deviceId":"0195f3a0-0000-7000-8000-000000000002"}""")]
    public async Task Remembering_nobody_it_offers_to_retry(string? remembered)
    {
        if (remembered is not null)
        {
            Memory.Texts[DeviceSession.MemberMemory] = remembered;
        }

        SignIn.SetResult(NoAnswer);

        await Session.StartAsync();

        Assert.Equal(SessionState.Unavailable, Session.State);
        Assert.Null(Session.Me);
    }

    [Fact]
    public async Task Retrying_still_unreachable_leaves_it_as_it_is()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        var changes = 0;
        Session.Changed += () => changes++;

        await Session.RetryAsync();

        Assert.True(Session.Unconfirmed);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task A_retry_that_fails_while_offering_to_retry_changes_nothing()
    {
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        var changes = 0;
        Session.Changed += () => changes++;

        await Session.RetryAsync();

        Assert.Equal(SessionState.Unavailable, Session.State);
        Assert.Equal(0, changes); // so it can't undo a retry that succeeded meanwhile
    }

    [Fact]
    public async Task Reaching_the_server_confirms_it_with_who_the_server_says()
    {
        Remember(Member with { DisplayName = "Ana María" }); // renamed since
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        SignIn.SetResult(SignedIn());

        await Session.RetryAsync();

        Assert.False(Session.Unconfirmed);
        Assert.Equal(Member, Session.Me);
        Assert.Equal(Member, RememberedMember());
    }

    [Fact]
    public async Task A_device_the_server_then_refuses_is_signed_out_and_forgets_the_member()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        var unpaired = 0;
        Session.Unpaired += () => unpaired++;
        SignIn.SetResult(new AuthResult(401, Refused: true));

        await Session.RetryAsync();

        Assert.Equal(SessionState.SignedOut, Session.State);
        Assert.False(Session.Unconfirmed);
        Assert.Null(RememberedMember());
        Assert.Equal(1, unpaired); // so what it kept goes too (AuthGate)
    }

    [Fact]
    public async Task Any_token_that_reaches_the_server_confirms_it_even_with_the_same_role()
    {
        Remember(Member with { DisplayName = "Ana María" });
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        SignIn.SetResult(SignedIn(Jwt("""{"role":"member"}""")));

        await Session.AccessTokenAsync(); // a screen's, or the outbox's, once the server is back

        Assert.False(Session.Unconfirmed);
        Assert.Equal(Member, Session.Me);
    }

    [Fact]
    public async Task Another_tab_signing_in_confirms_it()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        SignIn.SetResult(SignedIn());

        await Session.SignedInElsewhere();

        Assert.False(Session.Unconfirmed);
    }

    [Fact]
    public async Task Signing_out_forgets_what_the_device_remembers_first_even_if_the_server_never_answers()
    {
        await Session.StartAsync();
        Memory.Texts["categories"] = "[]"; // someone else's, remembered too
        Auth.Setup<int>("signOut", _ => true).SetResult(0);

        Assert.False(await Session.SignOutAsync());

        Assert.Empty(Memory.Texts);
    }

    [Fact]
    public async Task A_device_signing_out_before_it_is_confirmed_remembers_nothing_even_when_its_own_token_confirms_it()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        SignIn.SetResult(SignedIn(Jwt("""{"role":"member"}"""))); // the server is back: the sign-out's own token confirms the member
        Auth.Setup<int>("signOut", _ => true).SetResult(0); // then its answer is lost

        Assert.False(await Session.SignOutAsync());

        Assert.False(Session.Unconfirmed); // confirmed meanwhile, and shown
        Assert.Empty(Memory.Texts); // but nothing to open as
    }

    [Fact]
    public async Task A_sign_out_whose_answer_is_lost_forgets_what_another_tab_remembered_meanwhile()
    {
        await Session.StartAsync();
        var signOut = Auth.Setup<int>("signOut", _ => true); // no answer yet
        var signingOut = Session.SignOutAsync();
        await Until(() => signOut.Invocations.Count == 1);
        await using var otherTab = new DeviceSession(new BrowserTransport(JSInterop.JSRuntime), new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") }, Memory);
        await otherTab.StartAsync(); // signs in meanwhile, sharing the browser's memory: remembers the member
        Assert.NotEmpty(Memory.Texts);

        signOut.SetResult(0); // the answer is lost

        Assert.False(await signingOut);
        Assert.Empty(Memory.Texts);
    }

    private static async Task Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "It didn't happen.");
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Signed_out_it_forgets_everything_the_device_remembers()
    {
        await Session.StartAsync();
        Memory.Texts["categories"] = "[]";

        Session.SignedOutElsewhere();

        Assert.Empty(Memory.Texts);
    }

    [Fact]
    public async Task Signed_out_in_another_tab_it_forgets_the_member()
    {
        await Session.StartAsync();

        Session.SignedOutElsewhere();

        Assert.Null(RememberedMember());
    }

    [Fact]
    public async Task A_token_with_another_role_confirms_a_remembered_member_and_remembers_the_new_role()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        SignIn.SetResult(SignedIn(Jwt("""{"role":"admin"}""")));

        await Session.AccessTokenAsync();

        Assert.False(Session.Unconfirmed);
        Assert.Equal(MemberRole.Admin, RememberedMember()!.Role);
    }

    [Fact]
    public async Task Signed_out_while_it_recalls_the_member_it_stays_signed_out()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        Memory.HoldReads = new TaskCompletionSource();
        var starting = Session.StartAsync();

        Session.SignedOutElsewhere(); // another tab signed this device out meanwhile
        Memory.HoldReads.SetResult();
        await starting;

        Assert.Equal(SessionState.SignedOut, Session.State);
    }

    // ---- The app's part (AuthGate): when it tries again

    [Fact]
    public void Opened_remembered_the_app_shows_its_screens()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Contains("Ana", app.Markup, StringComparison.Ordinal)); // the greeting, not «Sin conexión»
        Assert.DoesNotContain("Sin conexión", app.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)] // the connection came back
    [InlineData(false)] // the app came back to the front
    public void A_remembered_device_signs_in_for_real_when_the_server_may_be_reachable(bool connection)
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.True(Session.Unconfirmed));
        SignIn.SetResult(SignedIn());

        Reachable(connection);

        app.WaitForAssertion(() => Assert.False(Session.Unconfirmed));
    }

    [Fact]
    public void Sin_conexion_tries_again_by_itself_when_the_connection_comes_back()
    {
        SignIn.SetResult(NoAnswer);
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Contains("Sin conexión", app.Markup, StringComparison.Ordinal));
        SignIn.SetResult(SignedIn());

        Reachable(connection: true);

        app.WaitForAssertion(() => Assert.Equal(SessionState.SignedIn, Session.State));
    }

    [Fact]
    public void The_connection_coming_back_is_tried_once_it_has_settled_once_for_many()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.True(Session.Unconfirmed));
        var signIns = Calls("signIn");
        var connection = Services.GetRequiredService<AppConnection>();

        connection.OnBack();
        connection.OnBack(); // the network flapping
        Clock.Advance(AppConnection.Settle - TimeSpan.FromMilliseconds(1));
        Assert.Equal(signIns, Calls("signIn")); // not yet: the network may not carry requests at once
        Clock.Advance(TimeSpan.FromMilliseconds(1));

        app.WaitForAssertion(() => Assert.Equal(signIns + 1, Calls("signIn")));
    }

    [Fact]
    public async Task Closing_the_app_drops_a_try_still_settling()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.True(Session.Unconfirmed));
        var signIns = Calls("signIn");
        Services.GetRequiredService<AppConnection>().OnBack();

        await DisposeComponentsAsync();
        Clock.Advance(AppConnection.Settle);

        Assert.Equal(signIns, Calls("signIn"));
    }

    [Fact]
    public void A_device_signed_in_for_real_doesnt_sign_in_again_when_the_connection_comes_back()
    {
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal(SessionState.SignedIn, Session.State));
        var signIns = Calls("signIn");

        Reachable(connection: true);

        Assert.Equal(signIns, Calls("signIn"));
    }

    private void Reachable(bool connection)
    {
        if (connection)
        {
            Services.GetRequiredService<AppConnection>().OnBack();
            Clock.Advance(AppConnection.Settle);
        }
        else
        {
            Services.GetRequiredService<AppFocus>().OnReturned();
        }
    }

    [Fact]
    public async Task What_the_api_answers_while_remembered_is_no_answer_until_the_server_is_reached()
    {
        Remember(Member);
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();

        var result = await Services.GetRequiredService<ApiClient>().GetAsync<MeResponse>("api/me");

        Assert.Null(result.Status); // the screens say they couldn't load
    }
}
