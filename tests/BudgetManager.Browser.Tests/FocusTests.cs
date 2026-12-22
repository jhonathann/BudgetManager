using BudgetManager.Infrastructure.Categories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A screen reloads when the app comes back to the front (D29), through focus.js, in a real browser. A headless
/// browser never hides a tab (switching tabs or minimizing leaves every page "visible"), so the test plays the
/// browser's part: it reports the tab hidden, then visible again, as a browser does when you come back to it.
/// Everything after that (focus.js, AppFocus, the screen's reload) is the app's own.
/// </summary>
public sealed class FocusTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task Coming_back_to_the_tab_reloads_the_screen()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await Expect(tab.GetByText("No hay categorías activas")).ToBeVisibleAsync(); // its first load is done

        await ReportVisibilityAsync(tab, "hidden");
        await AddCategoryAsync("Viajes"); // from another device, while this tab is away
        await ReportVisibilityAsync(tab, "visible");

        // Until the app is watching (it starts right after signing in), a report can go unheard: say "visible" again a
        // few times. Nothing else reloads the screen, so the category showing up still means focus.js did it, on a
        // "visible" (it ignores "hidden").
        var viajes = tab.GetByText("Viajes");
        for (var attempt = 1; attempt < 5 && !await ShowsWithinAsync(viajes); attempt++)
        {
            await ReportVisibilityAsync(tab, "visible");
        }

        await Expect(viajes).ToBeVisibleAsync(); // without pressing "Actualizar"
    }

    /// <summary>What a browser does when the tab is hidden or shown: its visibility state changes, and it says so.</summary>
    private static async Task ReportVisibilityAsync(IPage tab, string state) =>
        await tab.EvaluateAsync(
            """
            state => {
                Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
                document.dispatchEvent(new Event('visibilitychange'));
            }
            """,
            state);

    private static async Task<bool> ShowsWithinAsync(ILocator locator)
    {
        try
        {
            await Expect(locator).ToBeVisibleAsync(new() { Timeout = 3_000 });
            return true;
        }
        catch (PlaywrightException)
        {
            return false;
        }
    }

    /// <summary>Adds a category, as someone does from another device.</summary>
    private async Task AddCategoryAsync(string name)
    {
        await using var scope = App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CategoryTree>().AddCategoryAsync(new(name, 0m), Ct);
    }
}
