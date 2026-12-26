using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// Ctrl+Enter opens «Nuevo movimiento» on a computer (#135, shortcut.js), in a real browser: from any screen, but not
/// over an open form, nor while typing in a field, nor with another key held, nor on a phone's narrow screen.
/// </summary>
public sealed class NewMovementKeyTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task Ctrl_Enter_opens_the_form_on_a_computer_and_leaves_fields_dialogs_and_phones_alone()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(1280, 800);
        await tab.GotoAsync("/");
        await Expect(tab.Locator(".new-movement")).ToBeVisibleAsync();
        var form = tab.Locator(".movement-dialog");

        // Until the app is listening (right after signing in), a press can go unheard: press again a few times. Once
        // a form is open, a press does nothing more (it has the focus, and the screen is busy).
        for (var attempt = 1; attempt < 5 && !await ShowsWithinAsync(form); attempt++)
        {
            await PressOnThePageAsync(tab, "Control+Enter");
        }

        await Expect(form).ToBeVisibleAsync(); // from Inicio, on Movimientos
        await Expect(tab).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/movements"));
        await tab.Keyboard.PressAsync("Control+Enter"); // with the form open: nothing more
        await Expect(form).ToHaveCountAsync(1);
        await tab.GetByRole(AriaRole.Button, new() { Name = "Cancelar" }).ClickAsync();
        await Expect(form).ToHaveCountAsync(0);
        await tab.WaitForTimeoutAsync(1_000); // the dialog's closing ends: until then the screen counts as busy

        await tab.Locator("input[aria-label='Buscar rubro, comercio o nota']").FocusAsync();
        await tab.Keyboard.PressAsync("Control+Enter"); // typing in a field
        await LeftAloneAsync(tab, form);
        await PressOnThePageAsync(tab, "Enter");
        await LeftAloneAsync(tab, form);
        await PressOnThePageAsync(tab, "Control+Shift+Enter");
        await LeftAloneAsync(tab, form);
        await tab.SetViewportSizeAsync(390, 844); // a phone
        await PressOnThePageAsync(tab, "Control+Enter");
        await LeftAloneAsync(tab, form);

        await tab.SetViewportSizeAsync(1280, 800);
        await PressOnThePageAsync(tab, "Control+Enter");
        await Expect(form).ToBeVisibleAsync(); // still listening: the presses above were left alone, not missed
    }

    /// <summary>The press opened nothing: a form it opened would show within a second (the first one did).</summary>
    private static async Task LeftAloneAsync(IPage tab, ILocator form)
    {
        await tab.WaitForTimeoutAsync(1_000);
        Assert.Equal(0, await form.CountAsync());
    }

    /// <summary>A key pressed with nothing focused (the page itself), as after clicking an empty part of it.</summary>
    private static async Task PressOnThePageAsync(IPage tab, string key)
    {
        await tab.EvaluateAsync("() => document.activeElement?.blur()");
        await tab.Keyboard.PressAsync(key);
    }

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
}
