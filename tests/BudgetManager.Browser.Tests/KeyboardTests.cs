using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The phone's keyboard shrinking the window (keyboard.js). Under a form (#143), the field being typed in stays in view:
/// Android's web view (the app) loses its own scroll to the field when the window resizes; a browser here doesn't
/// scroll on a resize at all, so the test starts from the form scrolled to its top, as the web view leaves it. While
/// it's up (#139), the tabs step aside. A resize stands for the keyboard: it opens (shorter) and closes (back again);
/// each waits for the page to handle it, so a check that the tabs stay can't pass before keyboard.js has run.
/// </summary>
public sealed class KeyboardTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task A_field_low_in_a_form_stays_in_view_when_the_keyboard_shrinks_the_window()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);
        await tab.GotoAsync("/movements");
        await tab.Locator(".shell-fab").ClickAsync();
        var note = tab.Locator(".movement-dialog .movement-note input");
        await note.FocusAsync();
        await tab.Locator(".movement-dialog .mud-dialog-content").EvaluateAsync("content => content.scrollTop = 0");

        await tab.SetViewportSizeAsync(390, 430); // the keyboard takes the lower half

        await Expect(note).ToBeFocusedAsync();
        await Expect(note).ToBeInViewportAsync();
    }

    [BrowserFact]
    public async Task The_tabs_step_aside_while_the_keyboard_is_up_and_come_back_when_it_closes()
    {
        var (tab, search, tabs) = await SearchingOnAPhoneAsync();
        await Expect(tabs).ToBeVisibleAsync(); // the field has the focus, the keyboard isn't up yet

        await ResizedAsync(tab, 390, 430); // it opens
        await Expect(tabs).ToBeHiddenAsync();

        await ResizedAsync(tab, 390, 844); // closed with the back gesture: the field keeps the focus
        await Expect(search).ToBeFocusedAsync();
        await Expect(tabs).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task The_tabs_come_back_when_the_focus_leaves_the_field_with_the_keyboard_up()
    {
        var (tab, search, tabs) = await SearchingOnAPhoneAsync();
        await ResizedAsync(tab, 390, 430);
        await Expect(tabs).ToBeHiddenAsync();

        await search.BlurAsync(); // a tap outside the field, before the window grows back

        await Expect(tabs).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task Moving_to_another_field_with_the_keyboard_up_keeps_the_tabs_aside()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await ResizedAsync(tab, 390, 844);
        await tab.GotoAsync("/movements");
        await tab.Locator(".shell-fab").ClickAsync();
        await tab.Locator(".movement-dialog .movement-merchant input").FocusAsync();
        await ResizedAsync(tab, 390, 430);
        await Expect(tab.Locator(".shell-tabbar")).ToBeHiddenAsync();

        await tab.Locator(".movement-dialog .movement-note input").FocusAsync();
        await ResizedAsync(tab, 390, 430); // its frames: the focus has moved and landed (no flicker in between)

        await Expect(tab.Locator(".shell-tabbar")).ToBeHiddenAsync();
    }

    [BrowserFact]
    public async Task The_focus_coming_back_before_the_keyboard_has_closed_keeps_the_tabs_aside() // as the «−» hands it back
    {
        var (tab, search, tabs) = await SearchingOnAPhoneAsync();
        await ResizedAsync(tab, 390, 430);
        await search.BlurAsync();
        await ResizedAsync(tab, 390, 430); // its frames, the window still short: not a measure

        await search.FocusAsync();
        await ResizedAsync(tab, 390, 430);

        await Expect(tabs).ToBeHiddenAsync();
    }

    [BrowserFact]
    public async Task A_shorter_window_with_nothing_to_type_in_leaves_the_tabs()
    {
        var (tab, search, tabs) = await SearchingOnAPhoneAsync();
        await search.BlurAsync();

        await ResizedAsync(tab, 390, 430);

        await Expect(tabs).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task A_window_shorter_for_another_reason_leaves_the_tabs_when_a_field_is_focused() // a split screen
    {
        var (tab, search, tabs) = await SearchingOnAPhoneAsync();
        await search.BlurAsync();
        await ResizedAsync(tab, 390, 430);

        await search.FocusAsync();
        await ResizedAsync(tab, 390, 430);

        await Expect(tabs).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task Turning_the_phone_with_the_keyboard_up_to_a_new_width_keeps_the_tabs_until_it_reopens() // first met while typing
    {
        var (tab, _, tabs) = await SearchingOnAPhoneAsync();
        await ResizedAsync(tab, 390, 430);

        await ResizedAsync(tab, 844, 200); // still under the 860px of the tabs' layout; its height without the keyboard unknown
        await Expect(tabs).ToBeVisibleAsync();

        await ResizedAsync(tab, 844, 390); // the keyboard closes, the field keeps the focus: the tallest it has been
        await ResizedAsync(tab, 844, 200); // and opens again
        await Expect(tabs).ToBeHiddenAsync();
    }

    [BrowserFact]
    public async Task Turning_the_phone_with_the_keyboard_up_keeps_the_tabs_aside() // each width keeps its own height
    {
        var (tab, search, tabs) = await SearchingOnAPhoneAsync();
        await search.BlurAsync();
        await ResizedAsync(tab, 844, 390); // turned once with no keyboard
        await ResizedAsync(tab, 390, 844);
        await search.FocusAsync();
        await ResizedAsync(tab, 390, 430);
        await Expect(tabs).ToBeHiddenAsync();

        await ResizedAsync(tab, 844, 200); // turned with the keyboard up

        await Expect(tabs).ToBeHiddenAsync();
    }

    [BrowserFact]
    public async Task The_new_version_bar_stays_while_the_keyboard_is_up_at_the_bottom_edge()
    {
        var (tab, _, tabs) = await SearchingOnAPhoneAsync();
        var bar = tab.Locator("#update-bar");
        await bar.EvaluateAsync("bar => bar.hidden = false"); // a new version waits
        await Expect(bar).ToBeVisibleAsync();
        Assert.Equal(844 - 84 - 28, await BottomAsync(bar)); // above the tabs, clear of their «+» (#127)

        await ResizedAsync(tab, 390, 430);

        await Expect(tabs).ToBeHiddenAsync();
        await Expect(bar).ToBeVisibleAsync();
        Assert.Equal(430 - 28, await BottomAsync(bar)); // in the tabs' place, just above the keyboard
    }

    private async Task<(IPage Tab, ILocator Search, ILocator Tabs)> SearchingOnAPhoneAsync()
    {
        await AddRubroAsync(); // Movimientos' search shows once there are rubros
        var tab = await PairAnaAsync();
        await ResizedAsync(tab, 390, 844);
        await tab.GotoAsync("/movements");
        await tab.Locator(".movement-search-toggle").ClickAsync();
        var search = tab.Locator(".movement-search input");
        await search.FocusAsync();
        await Expect(search).ToBeFocusedAsync();
        return (tab, search, tab.Locator(".shell-tabbar"));
    }

    // The window resized, and the page has handled it: its resize events run before the next frames.
    private static async Task ResizedAsync(IPage tab, int width, int height)
    {
        await tab.SetViewportSizeAsync(width, height);
        await tab.EvaluateAsync("() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)))");
    }

    private static async Task<double> BottomAsync(ILocator bar) => await bar.EvaluateAsync<double>("bar => bar.getBoundingClientRect().bottom");
}
