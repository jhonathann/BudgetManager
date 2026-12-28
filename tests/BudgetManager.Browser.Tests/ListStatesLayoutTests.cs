using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A list's states where budget.css overrides MudBlazor (#127), in a real browser (D28: checked after each MudBlazor
/// update): nothing to show (EmptyState, a dotted box with its screen's icon), loading (Loading, rows in a row's shape),
/// couldn't load (LoadFailed, one card with the error and «Reintentar»), and «Página no encontrada». Ingresos, whose
/// month starts empty, stands for every list.
/// </summary>
public sealed class ListStatesLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task An_empty_list_shows_its_screen_s_icon_in_a_dotted_box()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/income");

        var empty = tab.Locator(".empty-state");
        await Expect(empty).ToHaveCSSAsync("border-top-style", "dashed");
        await Expect(empty.Locator(".empty-state-icon svg")).ToBeVisibleAsync();
        await Expect(empty.Locator(".empty")).ToHaveCSSAsync("text-align", "center");
        var tile = empty.Locator(".empty-state-icon");
        Assert.Equal(await MiddleAsync(empty), await MiddleAsync(tile), tolerance: 1.0); // the icon over the words
        await Expect(tile).ToHaveCSSAsync("background-color", "rgb(20, 41, 23)"); // --bg-raised: the tiles' rule, shared
        Assert.Equal(await MiddleAsync(tile), await MiddleAsync(tile.Locator("svg")), tolerance: 1.0); // in the middle of its tile
    }

    [BrowserFact]
    public async Task While_it_loads_each_placeholder_is_a_row_with_a_tile_two_lines_and_an_amount()
    {
        var tab = await PairAnaAsync();
        await tab.RouteAsync("**/api/income**", _ => Task.CompletedTask); // the answer never comes
        await tab.GotoAsync("/income");

        var row = tab.Locator(".loading .loading-row").First;
        await Expect(row).ToHaveCSSAsync("display", "flex");
        Assert.Equal(64, Math.Round((await row.BoundingBoxAsync())!.Height));
        await Expect(row.Locator(".mud-skeleton")).ToHaveCountAsync(4);
        await Expect(row.Locator(".mud-skeleton").First).ToHaveCSSAsync("background-color", "rgb(28, 51, 31)"); // --bg-track
        Assert.Equal(12, Math.Round((await row.Locator(".loading-lines .mud-skeleton").First.BoundingBoxAsync())!.Height)); // drawn at its height
        await tab.UnrouteAllAsync(new() { Behavior = UnrouteBehavior.IgnoreErrors });
    }

    [BrowserFact]
    public async Task A_list_that_could_not_load_says_so_in_one_card_with_reintentar()
    {
        var tab = await PairAnaAsync();
        await tab.RouteAsync("**/api/income**", route => route.AbortAsync());
        await tab.GotoAsync("/income");

        var failed = tab.Locator(".load-failed");
        await Expect(failed).ToHaveCSSAsync("border-top-style", "solid");
        await Expect(failed.Locator(".mud-alert")).ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)"); // the card's tint, not MudBlazor's own
        await Expect(failed.Locator(".mud-alert")).ToHaveCSSAsync("padding-left", "0px");
        await Expect(failed.Locator(".mud-alert-message")).ToHaveCSSAsync("color", SoftRed);
        await Expect(failed.Locator(".mud-alert-icon")).ToHaveCSSAsync("color", SoftRed); // one red, as the app's other notices
        await Expect(failed.GetByRole(AriaRole.Button, new() { Name = "Reintentar" })).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task Pagina_no_encontrada_centres_its_icon_and_links_home()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/no-such-screen");

        var page = tab.Locator(".not-found");
        await Expect(page).ToHaveCSSAsync("text-align", "center");
        await Expect(page.Locator(".not-found-icon svg")).ToBeVisibleAsync();
        Assert.Equal(await MiddleAsync(page), await MiddleAsync(page.Locator(".not-found-icon")), tolerance: 1.0);
        var home = tab.GetByRole(AriaRole.Link, new() { Name = "Volver al inicio" });
        await Expect(home).ToHaveAttributeAsync("href", "./");

        await home.ClickAsync();

        await Expect(tab.Locator("h1")).ToHaveTextAsync("Hola, Ana"); // Inicio, inside the app
    }

    private const string SoftRed = "rgb(255, 179, 168)"; // --danger-text-soft

    // Where it is across, its middle.
    private static async Task<double> MiddleAsync(ILocator element)
    {
        var box = (await element.BoundingBoxAsync())!;
        return box.X + box.Width / 2;
    }
}
