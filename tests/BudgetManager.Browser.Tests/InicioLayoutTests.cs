using BudgetManager.Domain.Budgeting;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Movements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// Inicio in a real browser (#91): budget.css shows the four summary cards and the panel on wide screens, and the one
/// card, the banner and the accordion under 860px, which bUnit (no CSS) can't see. A made-up month (D12): two
/// categories with half the income each, one of them overspent.
/// </summary>
public sealed class InicioLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task A_wide_screen_has_the_four_cards_and_the_panel()
    {
        var tab = await OpenWithAMonthAsync(1280, 800);

        await Expect(tab.Locator(".summary-cards")).ToBeVisibleAsync();
        await Expect(tab.Locator(".overview-wide")).ToBeVisibleAsync();
        await Expect(tab.Locator(".summary-hero")).ToBeHiddenAsync();
        await Expect(tab.Locator(".overview-narrow")).ToBeHiddenAsync();
        await Expect(tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento" })).ToHaveCountAsync(1); // the "+" is hidden
        Assert.Equal(1, await tab.GetByRole(AriaRole.Region, new() { Name = "Resumen del mes" }).CountAsync()); // the hidden one isn't announced
        await Expect(tab.Locator("#category-panel-name")).ToHaveTextAsync("Comida");
        Assert.Equal("rgb(182, 156, 255)", await tab.Locator(".summary-cards .total-bar .mud-progress-linear-bar").First
            .EvaluateAsync<string>("bar => getComputedStyle(bar).backgroundColor")); // the design's purple, over MudBlazor's own colour rule

        await tab.Locator(".overview-wide button.category", new() { HasText = "Hogar" }).ClickAsync();

        await Expect(tab.Locator("#category-panel-name")).ToHaveTextAsync("Hogar");
    }

    [BrowserFact]
    public async Task A_phone_has_one_card_the_banner_and_the_accordion()
    {
        var tab = await OpenWithAMonthAsync(390, 844);

        await Expect(tab.Locator(".summary-hero")).ToBeVisibleAsync();
        await Expect(tab.Locator(".overview-narrow .over-alert")).ToHaveTextAsync("1 categoría excedida: Comida");
        await Expect(tab.Locator(".summary-cards")).ToBeHiddenAsync();
        await Expect(tab.Locator(".overview-wide")).ToBeHiddenAsync();
        await Expect(tab.Locator(".new-movement")).ToBeHiddenAsync(); // the "+" below does it
        var month = await tab.Locator(".month-switcher").BoundingBoxAsync();
        Assert.True(month!.Width > 340); // full width

        var card = tab.Locator(".overview-narrow .card-toggle", new() { HasText = "Comida" });
        await card.ClickAsync();

        await Expect(card).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(tab.Locator(".overview-narrow .card-detail .concept-name")).ToHaveTextAsync("Mercado");
    }

    private async Task<IPage> OpenWithAMonthAsync(int width, int height)
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(width, height);
        await AMonthAsync();
        await tab.ReloadAsync();
        await Expect(tab.Locator(".category:visible").First).ToBeVisibleAsync();
        return tab;
    }

    // This month: 1.000.000 of income, half to each category; Comida spent 600.000 (over), Hogar 300.000.
    private async Task AMonthAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var month = new DateOnly(today.Year, today.Month, 1);
        await using var scope = App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tree = services.GetRequiredService<CategoryTree>();
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddRubroAsync((await tree.AddConceptAsync(food.Id, "Mercado", Ct)).Id, "Supermercado", Ct);
        var rent = await tree.AddRubroAsync((await tree.AddConceptAsync(home.Id, "Vivienda", Ct)).Id, "Arriendo", Ct);
        await services.GetRequiredService<Allocations>().SetAsync(month, [(food.Id, 0.5m), (home.Id, 0.5m)], Ct);
        await using var db = App.Db();
        var ana = (await db.Members.SingleAsync(Ct)).Id;
        await services.GetRequiredService<IncomeEntries>().AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, month, 1_000_000m, null), ana, Ct);
        var ledger = services.GetRequiredService<MovementLedger>();
        await ledger.AddAsync(Guid.CreateVersion7(), new(market.Id, month, 600_000m, null, null), ana, Ct);
        await ledger.AddAsync(Guid.CreateVersion7(), new(rent.Id, month, 300_000m, null, null), ana, Ct);
    }
}
