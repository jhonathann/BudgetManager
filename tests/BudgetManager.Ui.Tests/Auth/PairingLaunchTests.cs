using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Auth;

/// <summary>A pairing link opened in the Android app (#122: Familia's QR, scanned): its code is filled in, never sent by itself.</summary>
public class PairingLaunchTests : UiTestContext
{
    private const string Site = "https://localhost/"; // the tests' site (UiTestContext)

    private PairingLaunch Launch => Services.GetRequiredService<PairingLaunch>();

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private static string? Code(IRenderedComponent<Routes> app) => app.FindAll("input")[0].GetAttribute("value");

    [Fact]
    public void Opened_while_the_app_starts_its_code_is_filled_in_and_waits_for_the_tap()
    {
        SignIn.SetResult(new AuthResult(401));
        Launch.Open(PairingLink.For(Site, "K7QM-2XPF"));

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("K7QM-2XPF", Code(app)));
        Assert.Equal(0, Calls("pair")); // a link never pairs by itself
        Assert.False(Launch.Waiting);
        Assert.DoesNotContain("K7QM", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Opened_while_the_pairing_screen_shows_it_replaces_the_code_from_any_thread()
    {
        SignIn.SetResult(new AuthResult(401));
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));
        app.FindAll("input")[0].Change("OLD1-CODE");
        app.FindAll("input")[1].Change("Mi teléfono");

        await Task.Run(() => Launch.Open(PairingLink.For(Site, "NEW2-CODE")), Xunit.TestContext.Current.CancellationToken);

        app.WaitForAssertion(() => Assert.Equal("NEW2-CODE", Code(app)));
        Assert.Equal("Mi teléfono", app.FindAll("input")[1].GetAttribute("value"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://localhost/pair")] // no code
    [InlineData("https://other.example/pair#K7QM-2XPF")]
    [InlineData("https://localhost/members#K7QM-2XPF")]
    [InlineData("intent://localhost/pair#K7QM-2XPF")]
    public void An_address_that_isn_t_a_pairing_link_with_a_code_asks_nothing(string? link)
    {
        Launch.Open(link);

        Assert.False(Launch.Waiting);
        Assert.Null(Launch.Take());
    }

    [Fact]
    public void A_new_code_takes_away_the_error_about_the_one_before()
    {
        SignIn.SetResult(new AuthResult(401));
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(new AuthResult(429));
        Launch.Open(PairingLink.For(Site, "OLD1-CODE"));
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));
        app.Find("form").Submit();
        app.WaitForAssertion(() => app.Find(".mud-alert-message"));

        Launch.Open(PairingLink.For(Site, "NEW2-CODE"));

        app.WaitForAssertion(() => Assert.Equal("NEW2-CODE", Code(app)));
        Assert.Empty(app.FindAll(".mud-alert-message"));
    }

    [Fact]
    public void An_answer_about_the_code_before_says_nothing_about_the_new_one()
    {
        SignIn.SetResult(new AuthResult(401));
        var pairing = Auth.Setup<AuthResult>("pair", _ => true);
        Launch.Open(PairingLink.For(Site, "OLD1-CODE"));
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));
        app.Find("form").Submit();
        app.WaitForAssertion(() => Assert.True(app.Find("button[type=submit]").HasAttribute("disabled")));
        Launch.Open(PairingLink.For(Site, "NEW2-CODE"));
        app.WaitForAssertion(() => Assert.Equal("NEW2-CODE", Code(app)));

        pairing.SetResult(new AuthResult(429));

        app.WaitForAssertion(() => Assert.False(app.Find("button[type=submit]").HasAttribute("disabled"))); // answered
        Assert.Empty(app.FindAll(".mud-alert-message"));
        Assert.Equal("NEW2-CODE", Code(app));
    }

    [Theory]
    [InlineData(true)] // opened by the link
    [InlineData(false)] // already open
    public void On_a_device_already_paired_a_message_says_so_and_the_screen_stays(bool starting)
    {
        if (starting)
        {
            Launch.Open(PairingLink.For(Site, "K7QM-2XPF"));
        }

        Navigation.NavigateTo("/devices");
        var app = Render<Routes>();
        if (!starting)
        {
            app.WaitForAssertion(() => app.Find(".shell-fab"));
            Launch.Open(PairingLink.For(Site, "K7QM-2XPF"));
        }

        app.WaitForAssertion(() => Assert.Contains("Este dispositivo ya está vinculado: el código es para otro.", app.Markup, StringComparison.Ordinal));
        Assert.Equal("/devices", new Uri(Navigation.Uri).AbsolutePath);
        Assert.False(Launch.Waiting); // let go
    }

    [Fact]
    public void Dropped_or_replaced_before_a_screen_takes_it()
    {
        Launch.Open(PairingLink.For(Site, "OLD1-CODE"));
        Launch.Open(PairingLink.For(Site, "NEW2-CODE"));
        Assert.Equal("NEW2-CODE", Launch.Take()); // the last one counts

        Launch.Open(PairingLink.For(Site, "OLD1-CODE"));
        Launch.Drop(); // the app left the front

        Assert.Null(Launch.Take());
    }

    [Theory]
    [InlineData(200)]
    [InlineData(401)] // the pairing screen
    public async Task Closed_screens_no_longer_take_it(int signIn)
    {
        if (signIn == 401)
        {
            SignIn.SetResult(new AuthResult(401));
        }

        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find(signIn == 401 ? "input" : ".shell-fab"));
        await DisposeComponentsAsync();

        Launch.Open(PairingLink.For(Site, "K7QM-2XPF"));

        Assert.Equal("K7QM-2XPF", Launch.Take()); // left for the screens that open next
    }
}
