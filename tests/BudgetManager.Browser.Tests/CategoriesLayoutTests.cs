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
        await ThreeCategoriesAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        var cards = tab.Locator(".tree-category");
        await Expect(cards).ToHaveCountAsync(3);

        var middle = cards.Nth(1); // MudBlazor's margin for an open panel spares only the first and the last
        await middle.Locator(".mud-expand-panel-header").ClickAsync();
        await Expect(middle.Locator(".tree-add-concept")).ToBeVisibleAsync();
        await middle.EvaluateAsync("e => Promise.all(e.getAnimations().map(a => a.finished))"); // MudBlazor animates the margin

        foreach (var card in new[] { middle, cards.First }) // one open, one closed
        {
            await Expect(card).ToHaveCSSAsync("border-top-left-radius", "16px");
            await Expect(card).ToHaveCSSAsync("border-top-width", "1px");
            // Read once, not waited for: a margin passing through 0 while it animates would pass a retried check.
            Assert.Equal("0px 0px", await card.EvaluateAsync<string>("e => { const s = getComputedStyle(e); return s.marginTop + ' ' + s.marginBottom; }"));
        }
    }

    [BrowserFact]
    public async Task An_archived_category_is_quieter_by_colour_its_text_at_full_strength()
    {
        await ThreeCategoriesAsync();
        await using (var scope = App.Services.CreateAsyncScope())
        {
            var tree = scope.ServiceProvider.GetRequiredService<CategoryTree>();
            var viajes = (await tree.ListAsync(includeArchived: false, Ct)).Single(c => c.Name == "Viajes");
            await tree.ArchiveCategoryAsync(viajes.Id, Ct);
        }

        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await tab.Locator(".tree-show-archived input").CheckAsync();
        var archived = tab.Locator(".tree-category.archived");

        await Expect(archived.Locator(".tree-category-head")).ToHaveCSSAsync("opacity", "1"); // fading it took its text below 4.5:1
        await Expect(archived.Locator(".tree-category-name")).ToHaveCSSAsync("color", "rgb(149, 168, 151)"); // --text-muted
        await Expect(archived.Locator(".category-dot")).ToHaveCSSAsync("opacity", "0.4");
        await Expect(archived.Locator(".archived-chip")).ToHaveCSSAsync("opacity", "1");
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
        await CaretAtAsync(balance, 1); // after the minus, not before it
        await balance.PressSequentiallyAsync("3");

        await Expect(balance).ToHaveValueAsync("-35"); // still negative
        await Expect(preview).ToHaveCSSAsync("color", Danger);

        await balance.EvaluateAsync("i => i.setSelectionRange(0, 0)"); // in front of the minus
        await balance.PressSequentiallyAsync("1");
        await Expect(balance).ToHaveValueAsync("-135"); // any minus is the sign: still negative
        await CaretAtAsync(balance, 2); // after the 1
        await Expect(preview).ToHaveCSSAsync("color", Danger);
    }

    [BrowserFact]
    public async Task A_late_write_of_the_tidy_text_leaves_the_caret_where_it_was_put()
    {
        // Under load the field's own render can land after money.js placed the caret: the raw keystroke, then the
        // tidy text again. Writing a different text moves a field's caret to its end; the tidy one must put it back.
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await tab.Locator(".tree-add-category").ClickAsync();
        var balance = tab.Locator(".mud-dialog .tree-item-balance input");
        await balance.FillAsync("");
        await balance.PressSequentiallyAsync("-35");
        await balance.EvaluateAsync("i => i.setSelectionRange(0, 0)");
        await balance.PressSequentiallyAsync("1");
        await Expect(balance).ToHaveValueAsync("-135");
        await CaretAtAsync(balance, 2);

        await balance.EvaluateAsync("i => { i.value = '1-35'; i.value = '-135'; }"); // late, as a slow render would

        Assert.Equal(2, await balance.EvaluateAsync<int>("i => i.selectionStart"));
        await balance.PressSequentiallyAsync("2"); // and typing goes on from there
        await Expect(balance).ToHaveValueAsync("-1.235");
    }

    [BrowserFact]
    public async Task The_minus_button_flips_what_was_just_typed_and_typing_goes_on_from_there()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await tab.Locator(".tree-add-category").ClickAsync();
        var balance = tab.Locator(".mud-dialog .tree-item-balance input");
        var sign = tab.Locator(".mud-dialog .money-sign");
        var preview = tab.Locator(".mud-dialog .tree-item-balance .mud-input-helper-text");
        await balance.FillAsync("");
        await balance.PressSequentiallyAsync("5");

        await sign.ClickAsync();
        await Expect(balance).ToHaveValueAsync("-5");
        await Expect(sign).ToHaveAttributeAsync("aria-pressed", "true");
        await balance.PressSequentiallyAsync("3");

        await Expect(balance).ToHaveValueAsync("-53");
        await Expect(preview).ToHaveCSSAsync("color", Danger);
    }

    // The tidy text is drawn first (the browser puts the caret at its end), then money.js puts the caret back: wait for
    // the caret, as for the text.
    private static async Task CaretAtAsync(ILocator input, int at)
    {
        for (var tries = 0; tries < 50 && await input.EvaluateAsync<int>("i => i.selectionStart") != at; tries++)
        {
            await Task.Delay(100, Ct);
        }

        Assert.Equal(at, await input.EvaluateAsync<int>("i => i.selectionStart"));
    }

    private async Task ThreeCategoriesAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var tree = scope.ServiceProvider.GetRequiredService<CategoryTree>();
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddCategoryAsync(new("Hogar", -20_000m), Ct);
        await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
    }
}
