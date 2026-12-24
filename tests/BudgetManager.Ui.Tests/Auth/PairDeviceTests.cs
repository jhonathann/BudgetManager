using System.Text.Json;
using BudgetManager.Contracts.Auth;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Auth;

public class PairDeviceTests : UiTestContext
{
    public PairDeviceTests() => SignIn.SetResult(new AuthResult(401));

    [Fact]
    public void Pairing_with_a_good_code_signs_in()
    {
        Auth.Setup<AuthResult>("pair", i => JsonSerializer.Deserialize<RedeemPairingCodeRequest>((string)i.Arguments[0]!, BudgetManager.Contracts.ContractJson.Options)
                == new RedeemPairingCodeRequest("K7QM-2XPF", "Portátil", BudgetManager.Domain.Members.DevicePlatform.Web))
            .SetResult(SignedIn(paired: true));
        var app = Ready();
        SignIn.SetResult(SignedIn()); // once paired, signing in works (the home page asks the API at once)

        Submit(app, " k7qm-2xpf ", " Portátil ");

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
    }

    [Theory]
    [InlineData(400, PairingProblems.InvalidCode, "El código no es válido o ya venció. Pide uno nuevo.")]
    [InlineData(400, "One or more validation errors occurred.", "Revisa el código y el nombre del dispositivo.")]
    [InlineData(400, null, "Revisa el código y el nombre del dispositivo.")]
    [InlineData(429, null, "Demasiados intentos. Espera un minuto y vuelve a intentarlo.")]
    [InlineData(0, null, "No hay conexión con el servidor. Revisa tu conexión e inténtalo de nuevo.")]
    [InlineData(500, null, "No se pudo vincular el dispositivo. Inténtalo de nuevo.")]
    [InlineData(102, null, "No se pudo vincular el dispositivo. Inténtalo de nuevo.")] // any other status
    public void A_failed_pairing_says_why_in_spanish(int status, string? title, string message)
    {
        var body = title is null ? null : JsonSerializer.Serialize(new { title, status });
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(new AuthResult(status, body));
        var app = Ready();

        Submit(app, "K7QM-2XPF", "Portátil");

        app.WaitForAssertion(() => Assert.Equal(message, app.Find(".mud-alert-message").TextContent.Trim()));
        Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"status":400}""")]
    [InlineData("""{"title":4}""")]
    public void A_problem_body_it_cannot_read_counts_as_a_rejection(string body)
    {
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(new AuthResult(400, body));
        var app = Ready();

        Submit(app, "K7QM-2XPF", "Portátil");

        app.WaitForAssertion(() => Assert.Equal("Revisa el código y el nombre del dispositivo.", app.Find(".mud-alert-message").TextContent.Trim()));
    }

    [Theory]
    [InlineData(0)]   // the sign-in after it couldn't reach the server
    [InlineData(500)]
    public void Paired_but_not_signed_in_offers_to_retry_without_a_code(int signInStatus)
    {
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(new AuthResult(signInStatus, Paired: true));
        var app = Ready();

        Submit(app, "K7QM-2XPF", "Portátil");

        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
        SignIn.SetResult(SignedIn());
        app.Find("button").Click();
        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
    }

    [Fact]
    public void Paired_but_who_is_signed_in_unknown_offers_to_retry()
    {
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(SignedIn(paired: true));
        Api.Respond("api/me", System.Net.HttpStatusCode.InternalServerError);
        var app = Ready();

        Submit(app, "K7QM-2XPF", "Portátil");

        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
    }

    [Theory]
    [InlineData("", "Portátil")]
    [InlineData("K7QM-2XPF", " ")]
    public void Both_fields_are_needed(string code, string name)
    {
        var app = Ready();

        Submit(app, code, name);

        Assert.Equal("Escribe el código y el nombre del dispositivo.", app.Find(".mud-alert-message").TextContent.Trim());
        Assert.Equal(0, Calls("pair"));
    }

    [Fact]
    public void A_browser_is_suggested_as_navegador()
    {
        var app = Ready();

        Assert.Equal("Navegador", app.FindAll("input")[1].GetAttribute("value"));
    }

    [Fact]
    public void The_android_app_is_suggested_as_telefono_and_pairs_as_android()
    {
        Services.AddAppSession<NoTokenYet>(); // the app's transport: nothing stored, so it shows pairing
        Api.Answer("api/pairing/redeem", new RedeemPairingCodeResponse(Guid.CreateVersion7(), Guid.CreateVersion7(), "device-1"), "POST");
        var app = Ready();

        Assert.Equal("Teléfono", app.FindAll("input")[1].GetAttribute("value"));
        Submit(app, "K7QM-2XPF", "Teléfono");
        app.WaitForAssertion(() => Assert.Single(Api.To("api/pairing/redeem", "POST")));
        Assert.Equal(BudgetManager.Domain.Members.DevicePlatform.Android, Api.Body<RedeemPairingCodeRequest>(Api.To("api/pairing/redeem", "POST").Single()).Platform);
    }

    private sealed class NoTokenYet : IDeviceTokenStore
    {
        private string? _token;

        public Task<string?> GetAsync() => Task.FromResult(_token);

        public Task SetAsync(string deviceToken)
        {
            _token = deviceToken;
            return Task.CompletedTask;
        }

        public Task RemoveAsync()
        {
            _token = null;
            return Task.CompletedTask;
        }
    }

    private IRenderedComponent<Routes> Ready()
    {
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));
        return app;
    }

    private static void Submit(IRenderedComponent<Routes> app, string code, string name)
    {
        app.FindAll("input")[0].Change(code);
        app.FindAll("input")[1].Change(name);
        app.Find("form").Submit();
    }
}
