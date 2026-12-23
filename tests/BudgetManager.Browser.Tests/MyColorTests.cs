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
    public async Task A_colour_that_did_not_save_leaves_the_saved_one_checked_and_can_be_picked_again()
    {
        var tab = await PairAnaAsync(); // the first member: the first colour, «Verde»
        await tab.GotoAsync("/devices");
        var fucsia = tab.Locator(".my-color input[aria-label='Fucsia']");
        await Expect(tab.Locator(".my-color input[aria-label='Verde']")).ToBeCheckedAsync();
        var failing = true;
        await tab.RouteAsync("**/api/me/color", route => failing ? route.FulfillAsync(new() { Status = 500 }) : route.ContinueAsync());

        await tab.Locator(".my-color .swatch[title='Fucsia']").ClickAsync();

        await Expect(tab.GetByText("No se pudo guardar tu color.", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(tab.Locator(".my-color input[aria-label='Verde']")).ToBeCheckedAsync(); // still the saved one
        await Expect(fucsia).Not.ToBeCheckedAsync();

        failing = false;
        await tab.Locator(".my-color .swatch[title='Fucsia']").ClickAsync(); // again: it is sent this time

        await Expect(tab.Locator(".my-color .swatch.chosen")).ToHaveAttributeAsync("title", "Fucsia");
    }
}
