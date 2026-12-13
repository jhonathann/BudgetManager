using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Auth;

public class PairDeviceTests : UiTestContext
{
    public PairDeviceTests() => SignIn.SetResult(new SignInResult(401));

    [Fact]
    public void Pairing_with_a_good_code_signs_in()
    {
        var pair = Auth.Setup<SignInResult>("pair", i => (string)i.Arguments[0]! == "K7QM-2XPF" && (string)i.Arguments[1]! == "Portátil");
        pair.SetResult(SignedIn());
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        Submit(app, " k7qm-2xpf ", " Portátil ");

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
    }

    [Theory]
    [InlineData(400, "The pairing code is invalid or has expired.", "El código no es válido o ya venció. Pide uno nuevo.")]
    [InlineData(400, null, "Revisa el código y el nombre del dispositivo.")]
    [InlineData(429, null, "Demasiados intentos. Espera un minuto y vuelve a intentarlo.")]
    [InlineData(0, null, "No hay conexión con el servidor. Revisa tu conexión e inténtalo de nuevo.")]
    [InlineData(500, null, "No se pudo vincular el dispositivo. Inténtalo de nuevo.")]
    [InlineData(401, null, "No se pudo vincular el dispositivo. Inténtalo de nuevo.")] // paired, but the sign-in after it failed
    [InlineData(102, null, "No se pudo vincular el dispositivo. Inténtalo de nuevo.")] // any other status
    public void A_failed_pairing_says_why_in_spanish(int status, string? title, string message)
    {
        Auth.Setup<SignInResult>("pair", _ => true).SetResult(new SignInResult(status, Title: title));
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        Submit(app, "K7QM-2XPF", "Portátil");

        app.WaitForAssertion(() => Assert.Equal(message, app.Find(".mud-alert-message").TextContent.Trim()));
        Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent);
    }

    [Fact]
    public void Paired_but_not_signed_in_asks_to_reload()
    {
        Auth.Setup<SignInResult>("pair", _ => true).SetResult(SignedIn());
        Api.Fail("api/me", System.Net.HttpStatusCode.InternalServerError);
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        Submit(app, "K7QM-2XPF", "Portátil");

        app.WaitForAssertion(() => Assert.Contains("Recarga la página", app.Find(".mud-alert-message").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "Portátil")]
    [InlineData("K7QM-2XPF", " ")]
    public void Both_fields_are_needed(string code, string name)
    {
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        Submit(app, code, name);

        Assert.Equal("Escribe el código y el nombre del dispositivo.", app.Find(".mud-alert-message").TextContent.Trim());
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "pair");
    }

    private static void Submit(IRenderedComponent<Routes> app, string code, string name)
    {
        var inputs = app.FindAll("input");
        inputs[0].Change(code);
        app.FindAll("input")[1].Change(name);
        app.Find("form").Submit();
    }
}
