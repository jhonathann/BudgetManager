using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Auth;

public class PairingLinkTests : UiTestContext
{
    private const string Base = "https://budget.example/";

    [Fact]
    public void A_code_goes_after_the_hash_and_comes_back_out()
    {
        var link = PairingLink.For(Base, "K7QM-2XPF");

        Assert.Equal("https://budget.example/pair#K7QM-2XPF", link);
        Assert.Equal("K7QM-2XPF", PairingLink.CodeIn(Base, link));
    }

    [Theory]
    [InlineData("https://budget.example/")]
    [InlineData("https://budget.example/pair")]
    [InlineData("https://budget.example/pair#")]
    [InlineData("https://budget.example/members#K7QM-2XPF")]
    [InlineData("https://budget.example/pair/x#K7QM-2XPF")]  // extra path segments
    [InlineData("https://budget.example/pair?x=1#K7QM-2XPF")] // a query
    [InlineData("https://other.example/pair#K7QM-2XPF")]      // another site
    public void Other_addresses_carry_no_code(string uri) => Assert.Null(PairingLink.CodeIn(Base, uri));

    [Theory]
    [InlineData("A B+C%D#E")]
    [InlineData("K7QM-2XPF")]
    public void Any_code_survives_the_round_trip(string code) =>
        Assert.Equal(code, PairingLink.CodeIn(Base, PairingLink.For(Base, code)));

    [Fact]
    public void The_address_is_read_without_regard_to_case_and_under_a_base_path()
    {
        Assert.Equal("K7QM-2XPF", PairingLink.CodeIn(Base, "HTTPS://BUDGET.EXAMPLE/PAIR#K7QM-2XPF"));
        Assert.Equal("K7QM-2XPF", PairingLink.CodeIn("https://host/app/", "https://host/app/pair#K7QM-2XPF"));
    }

    [Fact]
    public void The_qr_is_a_png_image()
    {
        var image = PairingLink.QrImage(PairingLink.For(Base, "K7QM-2XPF"));

        Assert.StartsWith("data:image/png;base64,", image, StringComparison.Ordinal);
        var png = Convert.FromBase64String(image["data:image/png;base64,".Length..]);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
    }

    [Fact]
    public void Opening_a_pairing_link_fills_in_the_code_and_pairing_leaves_the_link()
    {
        SignIn.SetResult(new AuthResult(401));
        Auth.Setup<AuthResult>("pair", i => ((string)i.Arguments[0]!).Contains("\"code\":\"K7QM-2XPF\"", StringComparison.Ordinal))
            .SetResult(SignedIn(paired: true));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(PairingLink.For(navigation.BaseUri, "K7QM-2XPF"));

        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("K7QM-2XPF", app.FindAll("input")[0].GetAttribute("value")));
        Assert.Equal(0, Calls("pair")); // a link never pairs by itself

        app.FindAll("input")[1].Change("Portátil");
        SignIn.SetResult(SignedIn()); // once paired, signing in works (the home page asks the API at once)
        app.Find("form").Submit();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
        Assert.Equal(navigation.BaseUri + "?mes=2026-12", navigation.Uri); // Inicio on this month (#91): the code is gone
    }

    [Fact]
    public void Pairing_from_the_pair_page_without_a_code_goes_home()
    {
        SignIn.SetResult(new AuthResult(401));
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(SignedIn(paired: true));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(PairingLink.Route);
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        app.FindAll("input")[0].Change("K7QM-2XPF");
        SignIn.SetResult(SignedIn()); // once paired, signing in works (the home page asks the API at once)
        app.Find("form").Submit();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent)); // not "ya está vinculado"
        Assert.Equal(navigation.BaseUri + "?mes=2026-12", navigation.Uri); // Inicio, on this month (#91)
    }

    [Fact]
    public void A_newer_link_opened_in_the_same_tab_fills_in_its_code()
    {
        SignIn.SetResult(new AuthResult(401));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(PairingLink.For(navigation.BaseUri, "OLD1-CODE"));
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("OLD1-CODE", app.FindAll("input")[0].GetAttribute("value")));

        app.InvokeAsync(() => navigation.NavigateTo(PairingLink.For(navigation.BaseUri, "NEW2-CODE")));

        app.WaitForAssertion(() => Assert.Equal("NEW2-CODE", app.FindAll("input")[0].GetAttribute("value")));
    }

    [Fact]
    public void A_failed_pairing_from_a_link_stays_on_it()
    {
        SignIn.SetResult(new AuthResult(401));
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(new AuthResult(429));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(PairingLink.For(navigation.BaseUri, "K7QM-2XPF"));
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        app.Find("form").Submit();

        app.WaitForAssertion(() => app.Find(".mud-alert-message"));
        Assert.EndsWith("/pair#K7QM-2XPF", navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void A_signed_in_device_opening_a_link_is_told_it_is_already_paired_and_the_code_leaves_the_address()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(PairingLink.For(navigation.BaseUri, "K7QM-2XPF"));

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Este dispositivo ya está vinculado", app.Find("h1").TextContent));
        Assert.Equal(navigation.BaseUri + PairingLink.Path, navigation.Uri);
    }
}
