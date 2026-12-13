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
    public void Other_addresses_carry_no_code(string uri) => Assert.Null(PairingLink.CodeIn(Base, uri));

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
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(SignedIn(paired: true));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/pair#K7QM-2XPF");

        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal("K7QM-2XPF", app.FindAll("input")[0].GetAttribute("value")));
        Assert.Equal(0, Calls("pair")); // a link never pairs by itself

        app.Find("form").Submit();

        app.WaitForAssertion(() => Assert.Equal("Hola, Ana", app.Find("h1").TextContent));
        Assert.Equal(navigation.BaseUri, navigation.Uri);
    }

    [Fact]
    public void A_failed_pairing_from_a_link_stays_on_it()
    {
        SignIn.SetResult(new AuthResult(401));
        Auth.Setup<AuthResult>("pair", _ => true).SetResult(new AuthResult(429));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/pair#K7QM-2XPF");
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find("input"));

        app.Find("form").Submit();

        app.WaitForAssertion(() => app.Find(".mud-alert-message"));
        Assert.EndsWith("/pair#K7QM-2XPF", navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void A_signed_in_device_opening_a_link_is_told_it_is_already_paired()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/pair#K7QM-2XPF");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Este dispositivo ya está vinculado", app.Find("h1").TextContent));
    }
}
