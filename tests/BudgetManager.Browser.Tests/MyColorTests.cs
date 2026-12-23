using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// «Tu color» on Mis dispositivos (#91), in a real browser: a colour that didn't save leaves the swatches showing the
/// saved one, for screen readers too (the browser's own radio state, which bUnit doesn't have), and can be picked again.
/// </summary>
public sealed class MyColorTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task A_colour_that_did_not_save_leaves_the_saved_one_checked_keeps_the_keyboard_s_place_and_can_be_picked_again()
    {
        var tab = await PairAnaAsync(); // the first member: the first colour, «Verde»
        await tab.GotoAsync("/devices");
        var verde = tab.Locator(".device-my-color input[aria-label='Verde']");
        var lila = tab.Locator(".device-my-color input[aria-label='Lila']");
        await Expect(verde).ToBeCheckedAsync();
        var failing = true;
        await tab.RouteAsync("**/api/me/color", route => failing ? route.FulfillAsync(new() { Status = 500 }) : route.ContinueAsync());

        await verde.FocusAsync();
        await tab.Keyboard.PressAsync("ArrowRight"); // the next colour, «Lila», picked with the keyboard

        await Expect(tab.GetByText("No se pudo guardar tu color.", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(verde).ToBeCheckedAsync(); // still the saved one, for screen readers too
        await Expect(lila).Not.ToBeCheckedAsync();
        Assert.True(await tab.EvaluateAsync<bool>("() => document.activeElement?.closest('.device-my-color') !== null")); // the keyboard keeps its place

        failing = false;
        await tab.Locator(".device-my-color .swatch[title='Lila']").ClickAsync(); // again: it is sent this time

        await Expect(tab.Locator(".device-my-color .swatch.chosen")).ToHaveAttributeAsync("title", "Lila");
    }
}
