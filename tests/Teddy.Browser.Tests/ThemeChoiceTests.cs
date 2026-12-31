using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Teddy.Browser.Tests;

/// <summary>
/// The look chosen on a device (#212), in a real browser: theme.js, which keeps it and applies it before the app starts,
/// with budget.css's colours and MudBlazor's going together. The tests' device is dark (BrowserFixture).
/// </summary>
public sealed class ThemeChoiceTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string LightPage = "rgb(239, 245, 240)", LightCard = "rgb(255, 255, 255)", LightBar = "#EFF5F0";
    private const string DarkPage = "rgb(7, 18, 10)", DarkCard = "rgb(15, 31, 19)", DarkBar = "#07120A";

    [BrowserFact]
    public async Task A_look_chosen_stays_whatever_the_device_does_and_automatic_follows_it_again()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/profile");
        await ShowsAsync(tab, DarkPage, DarkCard, [LightBar, DarkBar]); // as the device

        await PickAsync(tab, "Claro");
        await ShowsAsync(tab, LightPage, LightCard, [LightBar, LightBar]);
        await tab.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await tab.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await tab.WaitForTimeoutAsync(500); // time to follow it, which it must not
        await ShowsAsync(tab, LightPage, LightCard, [LightBar, LightBar]);

        await PickAsync(tab, "Automático");
        await ShowsAsync(tab, DarkPage, DarkCard, [LightBar, DarkBar]);
        await tab.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await ShowsAsync(tab, LightPage, LightCard, [LightBar, DarkBar]);

        await PickAsync(tab, "Oscuro");
        await ShowsAsync(tab, DarkPage, DarkCard, [DarkBar, DarkBar]);
    }

    [BrowserFact]
    public async Task It_shows_from_the_loading_screen_on_and_signing_out_keeps_it()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/profile");
        await PickAsync(tab, "Claro");
        await Expect(tab.Locator("body")).ToHaveCSSAsync("background-color", LightPage);
        await tab.EvaluateAsync("async () => (await import('/_content/Teddy.Ui/memory.js')).forgetAll()"); // as signing out does

        await tab.ReloadAsync();
        await Expect(tab.Locator(".device-card")).ToBeVisibleAsync();
        await ShowsAsync(tab, LightPage, LightCard, [LightBar, LightBar]);
        await Expect(tab.GetByRole(AriaRole.Radio, new() { Name = "Claro" })).ToBeCheckedAsync();

        await tab.RouteAsync("**/_framework/**", route => route.AbortAsync()); // the app never starts: only the page
        await tab.ReloadAsync();
        await Expect(tab.Locator(".start-loading")).ToHaveCSSAsync("background-color", LightPage);
    }

    [BrowserFact]
    public async Task Where_nothing_can_be_stored_it_changes_until_the_page_is_reloaded()
    {
        await Context.AddInitScriptAsync("Object.defineProperty(window, 'localStorage', { get() { throw new DOMException('off', 'SecurityError'); } })");
        var tab = await Context.NewPageAsync();
        await tab.GotoAsync("/pair"); // a page with no one signed in is enough: the script is the page's

        await tab.EvaluateAsync("() => teddyTheme.choose('light')");

        await Expect(tab.Locator("body")).ToHaveCSSAsync("background-color", LightPage);
        Assert.Equal("light", await tab.EvaluateAsync<string>("() => teddyTheme.chosen()"));
    }

    private static Task PickAsync(IPage tab, string look) => tab.Locator(".theme-picker .mud-radio", new() { HasText = look }).ClickAsync();

    private static async Task ShowsAsync(IPage tab, string page, string card, string[] bars)
    {
        await Expect(tab.Locator("body")).ToHaveCSSAsync("background-color", page); // budget.css's colours
        await Expect(tab.Locator(".device-card")).ToHaveCSSAsync("background-color", card); // MudBlazor's
        Assert.Equal(bars, await tab.Locator("meta[name='theme-color']").EvaluateAllAsync<string[]>("tags => tags.map(t => t.content)"));
    }
}
