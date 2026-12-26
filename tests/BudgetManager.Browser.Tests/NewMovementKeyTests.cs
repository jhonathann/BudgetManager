using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// Ctrl+Enter opens «Nuevo movimiento» on a computer (#135, new-movement-key.js), in a real browser: from any screen,
/// but not over an open form, nor where the key is someone else's (a field being typed in, a focused link), nor with
/// another key held, a key held down, an input method composing, or the key already taken, nor on a phone's narrow
/// screen. A focused switch or checkbox isn't typed in: there it opens the form.
/// </summary>
public sealed class NewMovementKeyTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task Ctrl_Enter_opens_the_form_on_a_computer_where_the_key_is_the_app_s()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(1280, 800);
        await tab.GotoAsync("/");
        await Expect(tab.Locator(".new-movement")).ToBeVisibleAsync();
        var form = tab.Locator(".movement-dialog");

        // Until the app is listening (right after signing in), a press can go unheard: press again a few times. Once
        // a form is open, a press does nothing more (the screen is busy).
        var attempt = 0;
        do
        {
            await PressOnThePageAsync(tab, "Control+Enter");
        }
        while (++attempt < 5 && !await ShowsWithinAsync(form));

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
        foreach (var field in new[] { "<textarea></textarea>", "<select><option>a</option></select>", "<div contenteditable=\"true\">a</div>" })
        {
            await FocusNewAsync(tab, field);
            await tab.Keyboard.PressAsync("Control+Enter");
            await LeftAloneAsync(tab, form);
        }

        var links = tab.Context.Pages.Count;
        await tab.Locator(".shell-side-nav a").First.FocusAsync();
        await tab.Keyboard.PressAsync("Control+Enter"); // the browser's: the link opens in a new tab
        await LeftAloneAsync(tab, form);
        Assert.Equal(links + 1, tab.Context.Pages.Count);

        await PressOnThePageAsync(tab, "Enter");
        await LeftAloneAsync(tab, form);
        await PressOnThePageAsync(tab, "Control+Shift+Enter");
        await LeftAloneAsync(tab, form);
        foreach (var held in new[] { "altKey: true", "metaKey: true", "repeat: true", "isComposing: true" })
        {
            await DispatchAsync(tab, held);
            await LeftAloneAsync(tab, form);
        }

        await tab.EvaluateAsync("() => document.addEventListener('keydown', e => e.preventDefault(), { capture: true, once: true })");
        await DispatchAsync(tab, "bubbles: true"); // taken first by another handler
        await LeftAloneAsync(tab, form);

        await tab.SetViewportSizeAsync(390, 844); // a phone
        await PressOnThePageAsync(tab, "Control+Enter");
        await LeftAloneAsync(tab, form);

        await tab.SetViewportSizeAsync(1280, 800);
        await FocusNewAsync(tab, "<input type=\"checkbox\">"); // a switch keeps the focus after a click
        await tab.Keyboard.PressAsync("Control+Enter");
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

    /// <summary>Ctrl+Enter as a browser reports it with something else about it (the page's own event).</summary>
    private static async Task DispatchAsync(IPage tab, string extra) =>
        await tab.EvaluateAsync(
            "extra => document.body.dispatchEvent(new KeyboardEvent('keydown', Object.assign({ key: 'Enter', ctrlKey: true, bubbles: true, cancelable: true }, extra)))",
            System.Text.Json.JsonDocument.Parse("{" + System.Text.RegularExpressions.Regex.Replace(extra, @"(\w+):", "\"$1\":") + "}").RootElement);

    /// <summary>Puts an element of the test's own on the page, focused.</summary>
    private static async Task FocusNewAsync(IPage tab, string html) =>
        await tab.EvaluateAsync(
            "html => { const box = document.createElement('div'); box.innerHTML = html; const element = box.firstElementChild; document.body.append(element); element.focus(); }",
            html);
}
