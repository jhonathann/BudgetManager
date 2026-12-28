using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The new-version and error bars' look (#127, host.css), in a real browser: the new-version bar a card floating at the
/// bottom right on a computer and across the bottom on a phone, clear of the tabs' «+»; the error bar along the bottom
/// edge, its two actions a finger's size. Shown by hand here (a waiting worker, a failure), as the pages show them.
/// </summary>
public sealed class BarsLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task On_a_computer_the_new_version_bar_floats_at_the_bottom_right()
    {
        var tab = await HomeAsync(1280, 800);

        var bar = await ShownBarAsync(tab);

        Assert.Equal((1280 - 24, 800 - 16), (Math.Round(bar.X + bar.Width), Math.Round(bar.Y + bar.Height)));
        Assert.Equal(440, Math.Round(bar.Width));
        var scroll = await tab.EvaluateAsync<double>("() => parseFloat(getComputedStyle(document.documentElement).scrollPaddingBottom)");
        Assert.True(scroll >= 800 - bar.Y, $"a field stops {scroll}px up, the card starts {800 - bar.Y}px up"); // a field brought into view stays clear
    }

    [BrowserFact]
    public async Task On_a_phone_the_new_version_bar_crosses_the_bottom_clear_of_the_tabs_plus()
    {
        var tab = await HomeAsync(390, 844);

        var bar = await ShownBarAsync(tab);
        var plus = (await tab.Locator(".shell-fab").BoundingBoxAsync())!;

        Assert.Equal((12, 390 - 24), (Math.Round(bar.X), Math.Round(bar.Width)));
        Assert.True(bar.Y + bar.Height + 8 <= plus.Y, $"the bar ends at {bar.Y + bar.Height}, the «+» starts at {plus.Y}");
        await Expect(tab.Locator("#update-bar button")).ToHaveCSSAsync("min-height", "44px");
    }

    [BrowserFact]
    public async Task On_a_phone_the_content_and_a_field_scrolled_into_view_stay_clear_of_a_three_line_message()
    {
        var tab = await HomeAsync(390, 844);
        await ShowUpdateBarAsync(tab);
        await tab.Locator("#update-bar .update-bar-text").EvaluateAsync( // the Android app's longest (UpdateBar)
            "text => text.textContent = 'Permite que Teddy instale apps y vuelve a tocar «Actualizar».'");
        Assert.True(await tab.Locator("#update-bar .update-bar-text").EvaluateAsync<bool>(
            "text => text.getBoundingClientRect().height >= 3 * parseFloat(getComputedStyle(text).fontSize) * 1.1"), "the message takes three lines"); // a line is 1.1 to 1.3 times its size

        var bar = (await tab.Locator("#update-bar").BoundingBoxAsync())!;
        var paddings = await tab.EvaluateAsync<double[]>(
            "() => [parseFloat(getComputedStyle(document.querySelector('.shell-content')).paddingBottom), parseFloat(getComputedStyle(document.documentElement).scrollPaddingBottom)]");
        var (content, scroll) = (paddings[0], paddings[1]);

        var covered = 844 - bar.Y; // from the card's top to the bottom edge
        Assert.True(content - 20 >= covered, $"the content ends {content - 20}px up, the card starts {covered}px up"); // .shell-content's own 20px
        Assert.True(scroll >= covered, $"a field stops {scroll}px up, the card starts {covered}px up");
    }

    [BrowserFact]
    public async Task The_error_bar_spans_the_bottom_with_its_actions_a_finger_s_size()
    {
        var tab = await HomeAsync(390, 844);
        var bar = tab.Locator("#blazor-error-ui");

        await bar.EvaluateAsync("bar => bar.style.display = 'block'"); // as Blazor shows it
        var box = (await bar.BoundingBoxAsync())!;

        Assert.Equal((0, 390, 844), (Math.Round(box.X), Math.Round(box.Width), Math.Round(box.Y + box.Height)));
        var close = (await bar.Locator(".dismiss").BoundingBoxAsync())!;
        Assert.Equal((44, 44), (Math.Round(close.Width), Math.Round(close.Height)));
        Assert.Equal(44, Math.Round((await bar.Locator(".reload").BoundingBoxAsync())!.Height));
    }

    private async Task<IPage> HomeAsync(int width, int height)
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(width, height);
        await tab.GotoAsync("/");
        await Expect(tab.Locator("h1")).ToHaveTextAsync("Hola, Ana");
        return tab;
    }

    private static async Task<LocatorBoundingBoxResult> ShownBarAsync(IPage tab) => (await (await ShowUpdateBarAsync(tab)).BoundingBoxAsync())!;
}
