using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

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
        Assert.Equal(4, await amount.EvaluateAsync<int>("i => i.selectionStart")); // after "19.8"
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
        Assert.Equal(2, await amount.EvaluateAsync<int>("i => i.selectionStart"));
    }

    [BrowserFact]
    public async Task A_letter_typed_goes_even_when_the_amount_reads_as_before()
    {
        var amount = await OpenAmountAsync();
        await amount.PressSequentiallyAsync("1234a");

        await Expect(amount).ToHaveValueAsync("1.234");
    }

    // Movimientos' "Nuevo movimiento" form, its amount field, focused.
    private async Task<ILocator> OpenAmountAsync()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/movements");
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
        var amount = tab.Locator(".movement-dialog .movement-amount input");
        await amount.ClickAsync();
        await Expect(amount).ToBeFocusedAsync();
        return amount;
    }
}
