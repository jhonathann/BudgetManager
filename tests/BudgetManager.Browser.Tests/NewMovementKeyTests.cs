using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// Ctrl+Enter opens «Nuevo movimiento» on a computer (#135, new-movement-key.js), in a real browser: from any screen,
/// but not over an open form, nor where the key is someone else's (a field being typed in, a focused link), nor with
/// another key held, a key held down, an input method composing, or the key already taken, nor on a phone's narrow
/// screen. A focused switch or checkbox isn't typed in: there it opens the form. Within the open form, Ctrl+Enter saves it
/// (#162), from the amount (money.js has its own keys) as from a text field or a date being typed, and from a choice
/// (where the page's key, left out over the form, hears it too) without opening a second form.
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

        await tab.Locator(".shell-side-nav a").First.FocusAsync();
        var opened = await tab.Context.RunAndWaitForPageAsync(() => tab.Keyboard.PressAsync("Control+Enter")); // the browser's: the link opens in a new tab
        await opened.CloseAsync();
        await LeftAloneAsync(tab, form);

        await PressOnThePageAsync(tab, "Enter");
        await LeftAloneAsync(tab, form);
        await PressOnThePageAsync(tab, "Control+Shift+Enter");
        await LeftAloneAsync(tab, form);
        foreach (var held in new object[] { new { altKey = true }, new { metaKey = true }, new { repeat = true }, new { isComposing = true } })
        {
            await DispatchAsync(tab, held);
            await LeftAloneAsync(tab, form);
        }

        await tab.EvaluateAsync("() => document.addEventListener('keydown', e => e.preventDefault(), { capture: true, once: true })");
        await DispatchAsync(tab, new { }); // taken first by another handler
        await LeftAloneAsync(tab, form);

        await tab.SetViewportSizeAsync(390, 844); // a phone
        await PressOnThePageAsync(tab, "Control+Enter");
        await LeftAloneAsync(tab, form);

        await tab.SetViewportSizeAsync(1280, 800);
        await FocusNewAsync(tab, "<input type=\"checkbox\">"); // a switch keeps the focus after a click
        await tab.Keyboard.PressAsync("Control+Enter");
        await Expect(form).ToBeVisibleAsync(); // still listening: the presses above were left alone, not missed
    }

    [BrowserFact]
    public async Task Ctrl_Enter_in_the_form_saves_it_from_the_amount_or_a_text_field()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(1280, 800);
        await tab.GotoAsync("/movements");
        var form = tab.Locator(".movement-dialog");

        foreach (var (amount, field) in new[] { ("12.000", ".movement-amount input"), ("34.000", ".movement-note input") })
        {
            await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
            await form.Locator(".movement-rubro input").FillAsync("Bus");
            await tab.Locator(".movement-rubro-options").GetByText("Bus").First.ClickAsync();
            await form.Locator(".movement-amount input").FillAsync(amount.Replace(".", "", StringComparison.Ordinal));
            await form.Locator(".movement-note input").FillAsync("Ida y vuelta");
            await form.Locator(field).FocusAsync();
            await tab.Keyboard.PressAsync("Control+Enter");

            await Expect(form).ToHaveCountAsync(0); // saved, as «Agregar» does
            await Expect(tab.Locator(".list-row.movement").Filter(new() { HasText = amount })).ToContainTextAsync("Ida y vuelta");
            await tab.WaitForTimeoutAsync(1_000); // the dialog's closing ends before the next opens
        }
    }

    [BrowserFact]
    public async Task Ctrl_Enter_saves_a_date_as_typed_and_from_a_choice_opens_no_second_form()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(1280, 800);
        await tab.GotoAsync("/movements");
        var form = tab.Locator(".movement-dialog");
        var today = DateOnly.FromDateTime(DateTime.Now);
        var typed = today.Day == 1 ? today.AddDays(1) : new DateOnly(today.Year, today.Month, 1); // this month, not today

        await FillAsync(tab, form, "56000");
        await form.GetByRole(AriaRole.Button, new() { Name = "Otra fecha" }).ClickAsync();
        await form.Locator(".movement-date input").FillAsync(typed.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture));
        await tab.Keyboard.PressAsync("Control+Enter"); // the field not left

        await Expect(form).ToHaveCountAsync(0);
        await tab.WaitForTimeoutAsync(1_000);
        await FillAsync(tab, form, "78000");
        await form.GetByRole(AriaRole.Radio, new() { Name = "Compra" }).FocusAsync(); // the page's key hears it too, and is left out
        await tab.Keyboard.PressAsync("Control+Enter");

        await Expect(form).ToHaveCountAsync(0);
        await tab.WaitForTimeoutAsync(1_000); // a second form would show by now
        await Expect(form).ToHaveCountAsync(0);
        await using var db = App.Db();
        Assert.Equal([(56_000m, typed), (78_000m, today)], [.. db.Movements.OrderBy(m => m.Amount).Select(m => new { m.Amount, m.OccurredOn }).AsEnumerable().Select(m => (m.Amount, m.OccurredOn))]);
    }

    // A new movement in Bus for this amount, in the form, not saved yet.
    private static async Task FillAsync(IPage tab, ILocator form, string amount)
    {
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
        await form.Locator(".movement-rubro input").FillAsync("Bus");
        await tab.Locator(".movement-rubro-options").GetByText("Bus").First.ClickAsync();
        await form.Locator(".movement-amount input").FillAsync(amount);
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
    private static async Task DispatchAsync(IPage tab, object extra) =>
        await tab.EvaluateAsync(
            "extra => document.body.dispatchEvent(new KeyboardEvent('keydown', Object.assign({ key: 'Enter', ctrlKey: true, bubbles: true, cancelable: true }, extra)))",
            extra);

    /// <summary>Puts an element of the test's own on the page, focused.</summary>
    private static async Task FocusNewAsync(IPage tab, string html) =>
        await tab.EvaluateAsync(
            "html => { const box = document.createElement('div'); box.innerHTML = html; const element = box.firstElementChild; document.body.append(element); element.focus(); }",
            html);
}
