using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The loading screen's own rules (#127, host.css), with the stylesheets both apps' pages load: the ring that turns keeps
/// turning with reduced motion (a spinner that stops looks stuck, as MudBlazor's would), and once the app has
/// downloaded, signing in says only «Cargando» (Blazor leaves its «100%» on the page). ShellTests checks the markup.
/// </summary>
public sealed class LoadingScreenTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task The_turning_ring_keeps_turning_with_reduced_motion()
    {
        var tab = await ScreenAsync("start-loading waiting");
        await tab.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });

        Assert.Equal(["1.2s", "infinite"], await tab.Locator("#test-loading .start-loading-ring").EvaluateAsync<string[]>(
            "ring => [getComputedStyle(ring).animationDuration, getComputedStyle(ring).animationIterationCount]"));
    }

    [BrowserFact]
    public async Task How_much_has_downloaded_shows_while_downloading_and_not_while_signing_in()
    {
        var tab = await ScreenAsync("start-loading");
        await tab.EvaluateAsync("() => document.documentElement.style.setProperty('--blazor-load-percentage-text', '\"100%\"')"); // as Blazor leaves it

        Assert.Equal("\"100%\"", await AfterTextAsync(tab));

        await tab.Locator("#test-loading").EvaluateAsync("screen => screen.classList.add('waiting')"); // signing in (StartLoading)

        Assert.Equal("none", await AfterTextAsync(tab));
    }

    // The app's page (its stylesheets loaded, the pairing screen up), with a loading screen added, its classes as given.
    private async Task<IPage> ScreenAsync(string classes)
    {
        var tab = await Context.NewPageAsync();
        await tab.GotoAsync("/");
        await tab.Locator("h1", new() { HasText = "Vincular este dispositivo" }).WaitForAsync();
        await tab.EvaluateAsync("""
            classes => document.body.insertAdjacentHTML('beforeend', `
                <div class="${classes}" role="status" id="test-loading">
                    <div class="start-loading-mark">
                        <svg class="start-loading-ring" viewBox="0 0 136 136" aria-hidden="true">
                            <circle class="start-loading-track" r="62" cx="68" cy="68" />
                            <circle class="start-loading-progress" r="62" cx="68" cy="68" />
                        </svg>
                    </div>
                    <div class="start-loading-text">Cargando</div>
                </div>`)
            """, classes);
        return tab;
    }

    private static Task<string> AfterTextAsync(IPage tab) =>
        tab.Locator("#test-loading .start-loading-text").EvaluateAsync<string>("text => getComputedStyle(text, '::after').content");
}
