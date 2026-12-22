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

        await Expect(tab.Locator(".overview-cards")).ToBeVisibleAsync();
        await Expect(tab.Locator(".overview-wide")).ToBeVisibleAsync();
        await Expect(tab.Locator(".overview-hero")).ToBeHiddenAsync();
        await Expect(tab.Locator(".overview-narrow")).ToBeHiddenAsync();
        await Expect(tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento" })).ToHaveCountAsync(1); // the "+" is hidden
        Assert.Equal(1, await tab.GetByRole(AriaRole.Region, new() { Name = "Resumen del mes" }).CountAsync()); // the hidden one isn't announced
        await Expect(tab.Locator("#category-panel-name")).ToHaveTextAsync("Comida");
        Assert.Equal("rgb(182, 156, 255)", await tab.Locator(".overview-cards .meter-fill").First
            .EvaluateAsync<string>("bar => getComputedStyle(bar).backgroundColor")); // the design's purple (--primary-focus)

        var greeting = await tab.Locator(".screen-header h1").BoundingBoxAsync();
        var month = await tab.Locator(".screen-header .month-switcher").BoundingBoxAsync();
        Assert.True(month!.Y < greeting!.Y + greeting.Height && month.X > greeting.X + greeting.Width); // beside the greeting, not under it
        var content = await tab.Locator(".shell-content").BoundingBoxAsync();
        Assert.True(content!.Width > 960); // Inicio uses more of a wide screen, up to 1440px
        Assert.Equal("none", await tab.Locator(".shell-logo").EvaluateAsync<string>("e => getComputedStyle(e, '::after').display")); // no new version waits
        await tab.EvaluateAsync("() => document.documentElement.classList.add('update-ready')"); // as register-service-worker.js does
        Assert.Equal("block", await tab.Locator(".shell-logo").EvaluateAsync<string>("e => getComputedStyle(e, '::after').display"));

        await tab.Locator(".overview-wide button.overview-card", new() { HasText = "Hogar" }).ClickAsync();

        await Expect(tab.Locator("#category-panel-name")).ToHaveTextAsync("Hogar");
    }

    [BrowserFact]
    public async Task A_phone_has_one_card_the_banner_and_the_accordion()
    {
        var tab = await OpenWithAMonthAsync(390, 844);

        await Expect(tab.Locator(".overview-hero")).ToBeVisibleAsync();
        await Expect(tab.Locator(".overview-overspent")).ToHaveTextAsync("1 categoría excedida: Comida");
        await Expect(tab.Locator(".overview-cards")).ToBeHiddenAsync();
        await Expect(tab.Locator(".overview-wide")).ToBeHiddenAsync();
        await Expect(tab.Locator(".new-movement")).ToBeHiddenAsync(); // the "+" below does it
        Assert.Equal(6, (await tab.Locator(".overview-hero .meter").BoundingBoxAsync())!.Height, precision: 0); // drawn, not collapsed
        var month = await tab.Locator(".month-switcher").BoundingBoxAsync();
        Assert.True(month!.Width > 340); // full width

        var card = tab.Locator(".overview-narrow .overview-card-toggle", new() { HasText = "Comida" });
        await card.ClickAsync();

        await Expect(card).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(tab.Locator(".overview-narrow .overview-detail .breakdown-concept-name")).ToHaveTextAsync("Mercado");
    }

    [BrowserFact]
    public async Task Inicio_s_styles_stay_on_inicio()
    {
        var tab = await PairAnaAsync();
        await AMonthAsync();
        await tab.GotoAsync("/categories");
        var panel = tab.Locator(".mud-expand-panel.category").First;
        await panel.Locator(".mud-expand-panel-header").ClickAsync();
        var rubro = panel.Locator(".rubro").First;
        await Expect(rubro).ToBeVisibleAsync();

        // Categorías has category, concept and rubro classes too: none of Inicio's border, divider or row layout reaches them.
        Assert.Equal("0px", await StyleAsync(panel, "borderTopWidth"));
        Assert.Equal("0px", await StyleAsync(panel.Locator(".concept").First, "borderBottomWidth"));
        Assert.NotEqual("space-between", await StyleAsync(rubro, "justifyContent"));
        Assert.NotEqual("20px", await StyleAsync(rubro, "paddingLeft"));
    }

    private static Task<string> StyleAsync(ILocator element, string property) =>
        element.EvaluateAsync<string>($"e => getComputedStyle(e).{property}");

    [BrowserFact]
    public async Task On_a_big_screen_inicio_stops_at_1440px()
    {
        var tab = await OpenWithAMonthAsync(2400, 1200);

        Assert.Equal(1440, (await tab.Locator(".shell-content").BoundingBoxAsync())!.Width, precision: 0);
    }

    private async Task<IPage> OpenWithAMonthAsync(int width, int height)
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(width, height);
        await AMonthAsync();
        await tab.ReloadAsync();
        await Expect(tab.Locator(".overview-card:visible").First).ToBeVisibleAsync();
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
