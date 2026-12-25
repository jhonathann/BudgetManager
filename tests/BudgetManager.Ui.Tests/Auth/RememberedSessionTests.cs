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

    private MeResponse? Remembered() =>
        Memory.Texts.TryGetValue(DeviceSession.MemberMemory, out var text) ? JsonSerializer.Deserialize<MeResponse>(text, ContractJson.Options) : null;

    [Fact]
    public async Task Signing_in_remembers_who()
    {
        await Session.StartAsync();

        Assert.Equal(Member, Remembered());
        Assert.False(Session.Remembered);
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
        Assert.True(Session.Remembered);
        Assert.Equal(Member, Session.Me);
        Assert.Empty(Api.To("api/me"));
    }

    [Fact]
    public async Task One_that_signs_in_but_cant_learn_who_opens_as_the_member_it_remembers_too()
    {
        Remember(Member);
        Api.Unreachable("api/me");

        await Session.StartAsync();

        Assert.True(Session.Remembered);
        Assert.Equal(Member, Session.Me);
    }

    [Theory]
    [InlineData(null)] // nothing remembered
    [InlineData("{not json")] // not something this app wrote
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

        Assert.True(Session.Remembered);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task Reaching_the_server_confirms_it_with_who_the_server_says()
    {
        Remember(Member with { DisplayName = "Ana María" }); // renamed since
        SignIn.SetResult(NoAnswer);
        await Session.StartAsync();
        SignIn.SetResult(SignedIn());

        await Session.RetryAsync();

        Assert.False(Session.Remembered);
        Assert.Equal(Member, Session.Me);
        Assert.Equal(Member, Remembered());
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
        Assert.False(Session.Remembered);
        Assert.Null(Remembered());
        Assert.Equal(1, unpaired); // so what it kept goes too (AuthGate)
    }

    [Fact]
    public async Task Signed_out_in_another_tab_it_forgets_the_member()
    {
        await Session.StartAsync();

        Session.SignedOutElsewhere();

        Assert.Null(Remembered());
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

        Assert.False(Session.Remembered);
        Assert.Equal(MemberRole.Admin, Remembered()!.Role);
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
        app.WaitForAssertion(() => Assert.True(Session.Remembered));
        SignIn.SetResult(SignedIn());

        Reachable(connection);

        app.WaitForAssertion(() => Assert.False(Session.Remembered));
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
