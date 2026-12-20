using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A screen reloads when the app comes back to the front (D29), through focus.js, in a real browser. A headless
/// browser never hides a tab (switching tabs or minimizing leaves every page "visible"), so the test plays the
/// browser's part: it reports the tab hidden, then visible again, as a browser does when you come back to it.
/// Everything after that (focus.js, AppFocus, the screen's reload) is the app's own. Names are made up (D12).
/// </summary>
public sealed class FocusTests(PostgresFixture postgres, BrowserFixture browser) : IAsyncLifetime
{
    private LiveApp _app = null!;
    private IBrowserContext _context = null!;

    public async ValueTask InitializeAsync()
    {
        _app = await LiveApp.StartAsync(postgres);
        _context = await Browsers.NewContextAsync(browser, _app);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Coming_back_to_the_tab_reloads_the_screen()
    {
        var tab = await Browsers.PairAsync(_context, _app, "Ana");
        await tab.GotoAsync("/categories");
        await Expect(tab.GetByRole(AriaRole.Heading, new() { Name = "Categorías" })).ToBeVisibleAsync();

        await ReportVisibilityAsync(tab, "hidden");
        await _app.AddCategoryAsync("Viajes"); // from another device, while this tab is away
        await ReportVisibilityAsync(tab, "visible");

        await Expect(tab.GetByText("Viajes")).ToBeVisibleAsync(); // without pressing "Actualizar"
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
}
