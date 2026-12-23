using BudgetManager.Infrastructure.Categories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// Categorías' look where budget.css overrides MudBlazor (#91, D28: checked after each MudBlazor update), and the opening
/// balance's minus with the caret where it was (money.js), in a real browser. Names and amounts are made up (D12).
/// </summary>
public sealed class CategoriesLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string Success = "rgb(126, 224, 138)"; // --success-text, #7EE08A
    private const string Danger = "rgb(255, 155, 140)"; // --danger-text, #FF9B8C

    [BrowserFact]
    public async Task Each_category_is_a_card_open_or_closed()
    {
        await TwoCategoriesAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        var cards = tab.Locator(".tree-category");
        await Expect(cards).ToHaveCountAsync(2);

        await cards.First.Locator(".mud-expand-panel-header").ClickAsync();
        await Expect(cards.First.Locator(".tree-add-concept")).ToBeVisibleAsync();

        foreach (var card in new[] { cards.First, cards.Last }) // one open, one closed
        {
            await Expect(card).ToHaveCSSAsync("border-top-left-radius", "16px");
            await Expect(card).ToHaveCSSAsync("border-top-width", "1px");
            await Expect(card).ToHaveCSSAsync("margin-top", "0px");
        }
    }

    [BrowserFact]
    public async Task A_minus_typed_before_the_digits_makes_the_balance_negative_with_the_caret_after_it()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await tab.Locator(".tree-add-category").ClickAsync();
        var balance = tab.Locator(".mud-dialog .tree-item-balance input");
        var preview = tab.Locator(".mud-dialog .tree-item-balance .mud-input-helper-text");
        await balance.FillAsync("");
        await balance.PressSequentiallyAsync("5");
        await Expect(preview).ToHaveCSSAsync("color", Success);

        await balance.EvaluateAsync("i => i.setSelectionRange(0, 0)"); // before the 5
        await balance.PressSequentiallyAsync("-");
        await Expect(balance).ToHaveValueAsync("-5");
        Assert.Equal(1, await balance.EvaluateAsync<int>("i => i.selectionStart")); // after the minus, not before it
        await balance.PressSequentiallyAsync("3");

        await Expect(balance).ToHaveValueAsync("-35"); // still negative
        await Expect(preview).ToHaveCSSAsync("color", Danger);
    }

    private async Task TwoCategoriesAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var tree = scope.ServiceProvider.GetRequiredService<CategoryTree>();
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddCategoryAsync(new("Hogar", -20_000m), Ct);
    }
}
