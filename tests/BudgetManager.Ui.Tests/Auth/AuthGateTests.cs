using System.Net;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Auth;

public class AuthGateTests : UiTestContext
{
    [Fact]
    public void A_signed_in_device_sees_the_app()
    {
        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
        Assert.Equal(SessionState.SignedIn, Session.State);
        var subscribe = Assert.Single(JSInterop.Invocations, i => i.Identifier == "subscribe");
        Assert.IsType<DotNetObjectReference<DeviceSession>>(subscribe.Arguments[0]); // other tabs can reach it
    }

    [Fact]
    public void A_device_that_is_not_paired_sees_pairing()
    {
        SignIn.SetResult(new AuthResult(401));

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
    }

    [Fact]
    public void Without_the_server_it_offers_to_retry_and_retrying_signs_in()
    {
        SignIn.SetResult(new AuthResult(0));
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));

        SignIn.SetResult(SignedIn());
        app.Find("button").Click();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
    }

    [Fact]
    public void A_sign_in_whose_profile_cannot_be_loaded_offers_to_retry()
    {
        Api.Respond("api/me", HttpStatusCode.InternalServerError);

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
    }

    [Fact]
    public void A_refused_access_token_is_forgotten_and_a_fresh_one_works()
    {
        Api.FailOnce("api/me", HttpStatusCode.Unauthorized); // a cached token the server no longer accepts

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
        Assert.Equal(1, Calls("forget"));
    }

    [Fact]
    public void A_refused_access_token_on_a_device_that_lost_its_pairing_shows_pairing()
    {
        Api.FailOnce("api/me", HttpStatusCode.Unauthorized);
        Auth.SetupVoid("forget", _ =>
        {
            SignIn.SetResult(new AuthResult(401)); // asking the server: the device was revoked
            return true;
        }).SetVoidResult();

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
    }

    [Fact]
    public void A_token_refused_twice_offers_to_retry()
    {
        Api.Respond("api/me", HttpStatusCode.Unauthorized);

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
    }

    [Fact]
    public void While_signing_in_it_shows_the_loading_screen_turning()
    {
        Auth.Setup<AuthResult>("signIn"); // a new handler with no result: the sign-in never answers

        var app = Render<Routes>();

        var screen = app.Find(".start-loading"); // the pages' own (#127), so it goes on from theirs without a jump
        Assert.Equal(["start-loading", "waiting"], screen.ClassList);
        Assert.Equal("status", screen.GetAttribute("role"));
        Assert.Equal("Cargando", screen.QuerySelector(".start-loading-text")!.TextContent);
        Assert.Equal(("_content/BudgetManager.Ui/teddy-256.png", ""), (screen.QuerySelector("img")!.GetAttribute("src"), screen.QuerySelector("img")!.GetAttribute("alt")));
        Assert.Equal("true", screen.QuerySelector("svg.start-loading-ring")!.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void A_failing_script_counts_as_unreachable()
    {
        SignIn.SetException(new JSException("navigator.locks is undefined"));

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
    }

    [Fact]
    public void Signing_out_in_another_tab_shows_pairing_here()
    {
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));

        app.InvokeAsync(Session.SignedOutElsewhere);

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        Assert.Null(Session.Me);
    }

    [Fact]
    public void A_tab_showing_pairing_joins_when_another_tab_signs_in()
    {
        SignIn.SetResult(new AuthResult(401));
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));

        SignIn.SetResult(SignedIn()); // the other tab's shared access token
        app.InvokeAsync(Session.SignedInElsewhere);

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
    }

    [Fact]
    public async Task A_signed_in_tab_ignores_another_tab_signing_in()
    {
        await Session.StartAsync();
        var signIns = Calls("signIn");

        await Session.SignedInElsewhere();

        Assert.Equal(signIns, Calls("signIn"));
    }

    [Fact]
    public async Task A_late_answer_does_not_undo_a_sign_out_from_another_tab()
    {
        Api.During = path =>
        {
            if (path == "api/me")
            {
                Session.SignedOutElsewhere(); // another tab signs out while this one loads who is signed in
            }
        };

        await Session.StartAsync();

        Assert.Equal(SessionState.SignedOut, Session.State);
        Assert.Null(Session.Me);
    }
}
