using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The phone's keyboard shrinking the window under a form (#143, keyboard.js): the field being typed in stays in view.
/// Android's web view (the app) loses its own scroll to the field when the window resizes; a browser here doesn't
/// scroll on a resize at all, so the test starts from the form scrolled to its top, as the web view leaves it.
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
}
