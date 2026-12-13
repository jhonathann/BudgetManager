using System.Net;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Auth;

public class AuthGateTests : UiTestContext
{
    [Fact]
    public void A_signed_in_device_sees_the_app()
    {
        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
        Assert.Equal(SessionState.SignedIn, Session.State);
    }

    [Fact]
    public void A_device_that_is_not_paired_sees_pairing()
    {
        SignIn.SetResult(new SignInResult(401));

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
    }

    [Fact]
    public void Without_the_server_it_offers_to_retry_and_retrying_signs_in()
    {
        SignIn.SetResult(new SignInResult(0));
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));

        SignIn.SetResult(SignedIn());
        app.Find("button").Click();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public void A_sign_in_whose_profile_cannot_be_loaded_counts_as_offline(HttpStatusCode status)
    {
        Api.Fail("api/me", status);

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
    }

    [Fact]
    public void While_signing_in_it_shows_it_is_loading()
    {
        Auth.Setup<SignInResult>("signIn"); // a new handler with no result: the sign-in never answers

        var app = Render<Routes>();

        Assert.NotNull(app.Find("[aria-label='Cargando']"));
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
}
