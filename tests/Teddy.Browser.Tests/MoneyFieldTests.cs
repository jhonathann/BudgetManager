using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Teddy.Browser.Tests;

/// <summary>
/// An amount field keeps its text tidy while typing (#91, MoneyField), through money.js, in a real browser: the caret
/// stays after the digits it was after, so fixing a digit mid-number doesn't send the next ones to the end, and what
/// can't be in an amount goes even when the text reads as before. Amounts are made up (D12).
/// </summary>
public sealed class MoneyFieldTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task Typing_in_the_middle_of_an_amount_keeps_the_caret_where_it_was()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("123456");
        await Expect(amount).ToHaveValueAsync("123.456");

        await amount.EvaluateAsync("i => i.setSelectionRange(1, 1)"); // after the "1"
        await amount.PressSequentiallyAsync("98"); // each digit moves the dots

        await Expect(amount).ToHaveValueAsync("19.823.456");
        await CaretAtAsync(amount, 4); // after "19.8"
    }

    [BrowserFact]
    public async Task A_zero_the_amount_drops_is_not_counted_where_the_caret_goes()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync(",5");
        await Expect(amount).ToHaveValueAsync("0,5");

        await amount.EvaluateAsync("i => i.setSelectionRange(1, 1)"); // after the "0", to type the pesos
        await amount.PressSequentiallyAsync("12"); // "01,5": the zero goes, the caret stays after the "1"

        await Expect(amount).ToHaveValueAsync("12,5");
        await CaretAtAsync(amount, 2);
    }

    [BrowserFact]
    public async Task A_late_write_of_the_tidy_text_leaves_the_caret_where_it_was_put()
    {
        // Under load the field's own render can land after money.js placed the caret: the raw keystroke, then the tidy
        // text again. Writing a different text moves a field's caret to its end; the tidy one must put it back.
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("123456");
        await amount.EvaluateAsync("i => i.setSelectionRange(1, 1)");
        await amount.PressSequentiallyAsync("9");
        await Expect(amount).ToHaveValueAsync("1.923.456");
        await CaretAtAsync(amount, 3); // after "1.9"

        await amount.EvaluateAsync("i => { i.value = '1923456'; i.value = '1.923.456'; }"); // late, as a slow render would

        Assert.Equal(3, await amount.EvaluateAsync<int>("i => i.selectionStart"));
        await amount.PressSequentiallyAsync("8"); // and typing goes on from there
        await Expect(amount).ToHaveValueAsync("19.823.456");
    }

    [BrowserFact]
    public async Task A_tap_releases_the_caret_so_a_write_of_the_same_text_leaves_it_alone()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("123456");
        await amount.EvaluateAsync("i => i.setSelectionRange(1, 1)");
        await amount.PressSequentiallyAsync("9");
        await CaretAtAsync(amount, 3);

        // A tap elsewhere in the number (the caret is theirs), then the same tidy text written again.
        await amount.EvaluateAsync("i => { i.dispatchEvent(new PointerEvent('pointerdown')); i.setSelectionRange(7, 7); i.value = '1.923.456'; }");

        Assert.Equal(7, await amount.EvaluateAsync<int>("i => i.selectionStart"));
    }

    [BrowserFact]
    public async Task An_arrow_key_releases_the_caret_too()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("123456");
        await amount.EvaluateAsync("i => i.setSelectionRange(1, 1)");
        await amount.PressSequentiallyAsync("9");
        await CaretAtAsync(amount, 3);

        await amount.PressAsync("ArrowRight");
        await amount.PressAsync("ArrowRight");
        await amount.EvaluateAsync("i => { i.value = '1.923.456'; }"); // the same tidy text, written again

        Assert.Equal(5, await amount.EvaluateAsync<int>("i => i.selectionStart"));
    }

    [BrowserFact]
    public async Task A_letter_typed_goes_even_when_the_amount_reads_as_before()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("1234");
        await Expect(amount).ToHaveValueAsync("1.234");

        foreach (var _ in Enumerable.Range(0, 3)) // each after the first gives the field the same text as it
        {
            await amount.PressSequentiallyAsync("a");
            await Expect(amount).ToHaveValueAsync("1.234");
        }
    }

    [BrowserFact]
    public async Task A_sum_keeps_the_caret_while_an_amount_in_it_is_fixed_and_turns_into_its_result_when_left()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("45000+1250*2");
        await Expect(amount).ToHaveValueAsync("45.000 + 1.250 × 2");
        await CaretAtAsync(amount, 18);

        await amount.EvaluateAsync("i => i.setSelectionRange(14, 14)"); // after the "1.250"
        await amount.PressSequentiallyAsync("0");
        await Expect(amount).ToHaveValueAsync("45.000 + 12.500 × 2");
        await CaretAtAsync(amount, 15);
        await Expect(amount.Page.Locator(".movement-amount .mud-input-helper-text")).ToHaveTextAsync("= $\u00A070.000");

        await amount.PressAsync("Tab");

        await Expect(amount).ToHaveValueAsync("70.000");
        await Expect(amount.Page.Locator(".movement-amount .mud-input-helper-text")).ToHaveTextAsync("Se guardará: $\u00A070.000.");
    }

    [BrowserFact]
    public async Task An_amount_deleted_from_a_sum_is_typed_again_in_its_place()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("45000+12*2");
        await Expect(amount).ToHaveValueAsync("45.000 + 12 × 2");

        await amount.EvaluateAsync("i => i.setSelectionRange(11, 11)"); // after the "12"
        await amount.PressAsync("Backspace");
        await amount.PressAsync("Backspace");
        await Expect(amount).ToHaveValueAsync("45.000 + × 2");
        await CaretAtAsync(amount, 8); // after the "+"
        await amount.PressSequentiallyAsync("13000");
        await Expect(amount).ToHaveValueAsync("45.000 + 13.000 × 2");
        await CaretAtAsync(amount, 15);

        await amount.EvaluateAsync("i => i.setSelectionRange(0, 6)"); // the first one
        await amount.PressAsync("Backspace");
        await Expect(amount).ToHaveValueAsync("+ 13.000 × 2");
        await amount.PressAsync("End");
        await amount.PressSequentiallyAsync("5"); // the caret is right past an empty place too
        await Expect(amount).ToHaveValueAsync("+ 13.000 × 25");
        await CaretAtAsync(amount, 13);
        await amount.PressAsync("Home");
        await amount.PressSequentiallyAsync("50");

        await Expect(amount).ToHaveValueAsync("50 + 13.000 × 25");
        await CaretAtAsync(amount, 2);
    }

    [BrowserFact]
    public async Task An_operator_typed_beside_another_takes_its_place_and_the_caret_stays_after_it()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("7+45000+12500");
        await Expect(amount).ToHaveValueAsync("7 + 45.000 + 12.500");

        await amount.EvaluateAsync("i => i.setSelectionRange(11, 11)"); // before the second "+"
        await amount.PressSequentiallyAsync("*");
        await Expect(amount).ToHaveValueAsync("7 + 45.000 × 12.500");
        await CaretAtAsync(amount, 12);
        await amount.PressSequentiallyAsync("+");

        await Expect(amount).ToHaveValueAsync("7 + 45.000 + 12.500");
        await CaretAtAsync(amount, 12);
    }

    [BrowserFact]
    public async Task An_operator_typed_again_after_the_sum_was_settled_stays_until_the_app_answers()
    {
        var amount = await OpenAmountAsync();

        // The script alone, as the app answers late in the Android app: "45.000+" typed and shown, settled, typed again.
        var left = await amount.Page.EvaluateAsync<string>("""
            async () => {
                const money = await import('/_content/Teddy.Ui/money.js');
                const input = document.body.appendChild(document.createElement('input'));
                money.track(input);
                const type = text => { input.value = text; input.dispatchEvent(new Event('input')); };
                type('45.000+');
                money.show(input, '45.000 +');
                money.show(input, '45.000');
                type('45.000+');
                await new Promise(done => setTimeout(done, 50));
                return input.value;
            }
            """);

        Assert.Equal("45.000+", left);
    }

    [BrowserFact]
    public async Task A_late_answer_to_a_keystroke_that_changed_nothing_says_nothing_of_the_next_one()
    {
        var amount = await OpenAmountAsync();

        // The script alone, as above: "×" typed twice, then "5" before the app answers the second "×".
        var left = await amount.Page.EvaluateAsync<string>("""
            async () => {
                const money = await import('/_content/Teddy.Ui/money.js');
                const input = document.body.appendChild(document.createElement('input'));
                money.track(input);
                const type = text => { input.value = text; input.dispatchEvent(new Event('input')); };
                type('11 ××');
                type('11 ×5');
                money.showUnchanged(input, '11 ×', '11 ××');
                type('11 ×5'); // again, as it went
                await new Promise(done => setTimeout(done, 50));
                return input.value;
            }
            """);

        Assert.Equal("11 ×5", left);
    }

    [BrowserFact]
    public async Task An_operator_goes_with_backspace()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("45000+1");
        await Expect(amount).ToHaveValueAsync("45.000 + 1");

        await amount.PressAsync("Backspace");
        await Expect(amount).ToHaveValueAsync("45.000 +");
        await amount.PressAsync("Backspace");

        await Expect(amount).ToHaveValueAsync("45.000");
    }

    [BrowserFact]
    public async Task On_a_phone_the_calculators_buttons_type_at_the_caret_without_leaving_the_field()
    {
        var amount = await OpenAmountAsync();
        var tab = amount.Page;
        await tab.SetViewportSizeAsync(390, 844);
        await amount.PressSequentiallyAsync("45000");
        await amount.EvaluateAsync("i => i.addEventListener('blur', () => i.dataset.left = 'yes')");

        await tab.Locator(".movement-amount ~ .money-calculator").ClickAsync();
        var times = tab.GetByRole(AriaRole.Button, new() { Name = "Por", Exact = true });
        Assert.Equal(44, (await times.BoundingBoxAsync())!.Height, precision: 0); // a finger's size
        await times.ClickAsync();
        await Expect(amount).ToHaveValueAsync("45.000 ×");
        await amount.PressSequentiallyAsync("2"); // the field still has the focus
        await Expect(amount).ToHaveValueAsync("45.000 × 2");

        await amount.EvaluateAsync("i => i.setSelectionRange(2, 2)"); // after the "45"
        await tab.GetByRole(AriaRole.Button, new() { Name = "Menos", Exact = true }).ClickAsync();

        await Expect(amount).ToHaveValueAsync("45 − 0 × 2");
        await CaretAtAsync(amount, 4); // after the operator
        await tab.Locator(".money-calculator").ClickAsync(); // closed, and the caret stays where it was
        await Expect(times).ToHaveCountAsync(0);
        await CaretAtAsync(amount, 4);
        Assert.Null(await amount.GetAttributeAsync("data-left"));
    }

    [BrowserFact]
    public async Task A_sum_stays_while_another_app_is_looked_at()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("45000+");
        await Expect(amount).ToHaveValueAsync("45.000 +");

        // What the browser sends when its window is left: the field stays the page's active one.
        await amount.EvaluateAsync("i => i.dispatchEvent(new FocusEvent('focusout', { bubbles: true }))");
        await amount.Page.WaitForTimeoutAsync(600); // past the moment it would turn into its result
        await amount.PressSequentiallyAsync("12500");

        await Expect(amount).ToHaveValueAsync("45.000 + 12.500");
    }

    [BrowserFact]
    public async Task Digits_past_the_most_an_amount_keeps_leave_the_caret_in_it()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("1234567890123+5");
        await Expect(amount).ToHaveValueAsync("1.234.567.890.123 + 5");

        await amount.EvaluateAsync("i => i.setSelectionRange(17, 17)"); // after the first amount
        await amount.PressSequentiallyAsync("99");

        await Expect(amount).ToHaveValueAsync("1.234.567.890.123 + 5");
        await CaretAtAsync(amount, 17);
    }

    [BrowserFact]
    public async Task A_sum_is_saved_as_its_result_with_one_click()
    {
        var amount = await OpenAmountAsync();
        var form = amount.Page.Locator(".movement-dialog");
        await form.Locator(".movement-rubro input").FillAsync("Bus");
        await amount.Page.Locator(".movement-rubro-options").GetByText("Bus").First.ClickAsync();
        await amount.ClickAsync();
        await amount.PressSequentiallyAsync("45000+12500");
        await form.Locator(".money-calculator").ClickAsync(); // the operators in sight: they go when the field is left

        await form.GetByRole(AriaRole.Button, new() { Name = "Agregar", Exact = true }).ClickAsync(new() { Delay = 100 }); // a real click's press

        await Expect(form).ToHaveCountAsync(0);
        await Expect(amount.Page.Locator(".list-row.movement")).ToContainTextAsync("57.500");
    }

    // Movimientos' "Nuevo movimiento" form, its amount field, focused.
    private async Task<ILocator> OpenAmountAsync()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/movements");
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
        var amount = await WatchedAsync(tab.Locator(".movement-dialog .movement-amount input"));
        await amount.ClickAsync();
        await Expect(amount).ToBeFocusedAsync();
        return amount;
    }
}
