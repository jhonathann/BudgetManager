using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The screens before signing in (#127, budget.css's .auth-screen) where budget.css overrides MudBlazor, in a real
/// browser (D28: checked after each MudBlazor update): the pairing card that fills a phone and is a card on a computer,
/// the code typed in wide capitals, «Sin conexión» a card everywhere, and room under them for the new-version bar.
/// </summary>
public sealed class AuthLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task On_a_phone_pairing_fills_the_screen_its_icon_alone_over_the_title()
    {
        var tab = await PairingAsync(390, 844);
        var card = tab.Locator(".auth-card");

        await Expect(card).ToHaveCSSAsync("border-top-style", "none");
        await Expect(card).ToHaveCSSAsync("box-shadow", "none");
        await Expect(card.Locator(".auth-brand img")).ToHaveCSSAsync("width", "64px");
        await Expect(card.Locator(".auth-brand-name")).ToBeHiddenAsync();
        await Expect(card.Locator("h1")).ToHaveCSSAsync("text-align", "center");
    }

    [BrowserFact]
    public async Task On_a_computer_pairing_is_a_card_with_teddy_s_icon_and_name()
    {
        var tab = await PairingAsync(1280, 800);
        var card = tab.Locator(".auth-card");

        await Expect(card).ToHaveCSSAsync("border-top-style", "solid");
        await Expect(card.Locator(".auth-brand img")).ToHaveCSSAsync("width", "40px");
        await Expect(card.Locator(".auth-brand-name")).ToHaveTextAsync("Teddy");
    }

    [BrowserFact]
    public async Task The_code_is_typed_in_wide_capitals()
    {
        var tab = await PairingAsync(390, 844);
        var code = tab.Locator(".pairing-code input");

        await Expect(code).ToHaveCSSAsync("text-transform", "uppercase");
        Assert.Equal(0.15, await SpacingAsync(code), 2);
    }

    [BrowserFact]
    public async Task On_a_short_phone_the_new_version_bar_leaves_vincular_clear_at_the_end()
    {
        var tab = await PairingAsync(360, 560); // the card is taller: the page scrolls
        var bar = tab.Locator("#update-bar");
        await bar.EvaluateAsync("bar => bar.hidden = false"); // a new version waits
        await Expect(bar).ToBeVisibleAsync();

        await tab.EvaluateAsync("() => window.scrollTo(0, document.documentElement.scrollHeight)");

        var button = (await tab.Locator(".auth-action").BoundingBoxAsync())!;
        var shown = (await bar.BoundingBoxAsync())!;
        Assert.True(button.Y + button.Height <= shown.Y, $"«Vincular» ends at {button.Y + button.Height}, the bar starts at {shown.Y}");
    }

    [BrowserFact]
    public async Task Sin_conexion_is_a_card_on_a_phone_too()
    {
        var tab = await Context.NewPageAsync();
        await tab.RouteAsync("**/api/auth/**", route => route.AbortAsync()); // the server can't be reached
        await tab.SetViewportSizeAsync(390, 844);
        await tab.GotoAsync("/");
        await Expect(tab.Locator("h1")).ToHaveTextAsync("Sin conexión");

        await Expect(tab.Locator(".auth-card")).ToHaveCSSAsync("border-top-style", "solid");
        await Expect(tab.Locator(".auth-card h1")).ToHaveCSSAsync("text-align", "center");
    }

    // A pairing code's spacing, as a share of its size (budget.css writes .15em).
    internal static async Task<double> SpacingAsync(ILocator text) =>
        await text.EvaluateAsync<double>("e => parseFloat(getComputedStyle(e).letterSpacing) / parseFloat(getComputedStyle(e).fontSize)");

    private async Task<IPage> PairingAsync(int width, int height)
    {
        var tab = await Context.NewPageAsync();
        await tab.SetViewportSizeAsync(width, height);
        await tab.GotoAsync("/");
        await Expect(tab.Locator("h1")).ToHaveTextAsync("Vincular este dispositivo");
        return tab;
    }
}
