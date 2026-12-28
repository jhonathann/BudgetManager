using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The loading screen's own rules (#127, host.css), with the stylesheets both apps' pages load and the web app's page's
/// own markup (ShellTests keeps it the same as StartLoading's): the ring that turns keeps turning with reduced motion
/// (a spinner that stops looks stuck, as MudBlazor's would); once the app has downloaded, signing in says only
/// «Cargando» (Blazor leaves its «100%» on the page); and the ring stays in the middle whatever is written under it,
/// so the page's screen goes on to StartLoading's without a jump.
/// </summary>
public sealed class LoadingScreenTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task The_turning_ring_keeps_turning_with_reduced_motion()
    {
        var tab = await ScreenAsync(turning: true);
        await tab.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });

        Assert.Equal(["1.2s", "infinite"], await tab.Locator("#test-loading .start-loading-ring").EvaluateAsync<string[]>(
            "ring => [getComputedStyle(ring).animationDuration, getComputedStyle(ring).animationIterationCount]"));
    }

    [BrowserFact]
    public async Task How_much_has_downloaded_shows_while_downloading_and_not_while_signing_in()
    {
        var tab = await ScreenAsync(turning: false);
        await DownloadedAsync(tab, "\"100%\""); // as Blazor leaves it

        Assert.Equal("\"100%\"", await AfterTextAsync(tab));

        await TurnAsync(tab); // signing in (StartLoading)

        Assert.Equal("none", await AfterTextAsync(tab));
    }

    [BrowserFact]
    public async Task The_ring_stays_in_the_middle_whatever_is_written_under_it()
    {
        var tab = await ScreenAsync(turning: false);
        await tab.SetViewportSizeAsync(390, 844);
        await tab.EvaluateAsync("() => document.documentElement.style.removeProperty('--blazor-load-percentage-text')"); // nothing downloaded yet

        var before = await PlacesAsync(tab);
        await DownloadedAsync(tab, "\"64%\"");
        var downloading = await PlacesAsync(tab);
        await TurnAsync(tab); // signing in: no figure under it
        var signingIn = await PlacesAsync(tab);

        double[] middle = [(390 - 136) / 2.0, (844 - 136) / 2.0, (844 - 136) / 2.0 + 136 + 22]; // the words 22px under it
        Assert.Equal([middle, middle, middle], [before, downloading, signingIn]);
    }

    // The ring's left and top, and where the words under it start.
    private static Task<double[]> PlacesAsync(IPage tab) => tab.EvaluateAsync<double[]>("""
        () => {
            const ring = document.querySelector('#test-loading .start-loading-mark').getBoundingClientRect();
            return [ring.left, ring.top, document.querySelector('#test-loading .start-loading-text').getBoundingClientRect().top];
        }
        """);

    // The app's page (its stylesheets loaded, the pairing screen up), with the web app's page's own loading screen
    // (fetched, not copied) added on top, turning or not.
    private async Task<IPage> ScreenAsync(bool turning)
    {
        var tab = await Context.NewPageAsync();
        await tab.GotoAsync("/");
        await tab.Locator("h1", new() { HasText = "Vincular este dispositivo" }).WaitForAsync();
        await tab.EvaluateAsync("""
            async turning => {
                const page = new DOMParser().parseFromString(await (await fetch('/')).text(), 'text/html');
                const screen = page.querySelector('#app > .start-loading');
                screen.id = 'test-loading';
                screen.classList.toggle('turning', turning);
                document.body.append(document.adoptNode(screen));
            }
            """, turning);
        return tab;
    }

    private static async Task DownloadedAsync(IPage tab, string text) =>
        await tab.EvaluateAsync("text => document.documentElement.style.setProperty('--blazor-load-percentage-text', text)", text);

    private static async Task TurnAsync(IPage tab) => await tab.Locator("#test-loading").EvaluateAsync("screen => screen.classList.add('turning')");

    private static Task<string> AfterTextAsync(IPage tab) =>
        tab.Locator("#test-loading .start-loading-text").EvaluateAsync<string>("text => getComputedStyle(text, '::after').content");
}
