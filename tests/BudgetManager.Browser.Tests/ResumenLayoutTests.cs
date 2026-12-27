using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Movements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// «Resumen» in a real browser (D34, #153 part 5): budget.css shows the table, all the top rubros and the charts' month
/// figures on wide screens, and under 860px the list, five top rubros until «Ver los 8», and charts without the figures
/// over and under each month, which bUnit (no CSS) can't see. A made-up year (D12): four categories of two rubros each
/// and a savings one, spending every month so far.
/// </summary>
public sealed class ResumenLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task A_wide_screen_has_the_table_every_top_rubro_and_the_months_figures()
    {
        var tab = await OpenWithAYearAsync(1280, 900);

        await Expect(tab.Locator(".summary-table")).ToBeVisibleAsync();
        await Expect(tab.Locator(".summary-list")).ToBeHiddenAsync();
        await Expect(tab.Locator(".summary-top-item:visible")).ToHaveCountAsync(8);
        await Expect(tab.Locator(".summary-top-all")).ToBeHiddenAsync();
        await Expect(tab.Locator(".summary-chart-total").First).ToBeVisibleAsync();
        await Expect(tab.Locator(".summary-flow-rates")).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task A_phone_has_the_list_five_top_rubros_until_it_asks_and_charts_without_the_months_figures()
    {
        var tab = await OpenWithAYearAsync(390, 844);

        await Expect(tab.Locator(".summary-table")).ToBeHiddenAsync();
        await Expect(tab.Locator(".summary-chart-total").First).ToBeHiddenAsync();
        await Expect(tab.Locator(".summary-flow-rates")).ToBeHiddenAsync();
        await Expect(tab.Locator(".summary-top-item:visible")).ToHaveCountAsync(5);
        Assert.True((await tab.Locator(".summary-plans").BoundingBoxAsync())!.Y < (await tab.Locator(".summary-top").BoundingBoxAsync())!.Y); // stacked
        Assert.True((await tab.Locator(".summary-list-toggle").First.BoundingBoxAsync())!.Height >= 44); // a finger's room

        Assert.True((await tab.Locator(".summary-top-all").BoundingBoxAsync())!.Height >= 44);

        await tab.GetByRole(AriaRole.Button, new() { Name = "Ver los 8" }).ClickAsync();
        await tab.Locator(".summary-list-toggle", new() { HasText = "Hogar" }).ClickAsync();

        await Expect(tab.Locator(".summary-top-item:visible")).ToHaveCountAsync(8);
        await Expect(tab.Locator(".summary-list-rubro .summary-list-name")).ToHaveTextAsync(["Hogar A", "Hogar B"]);
        var march = tab.GetByRole(AriaRole.Link, new() { Name = $"Mar $ 200.000: movimientos de Hogar, marzo de {Year}" });
        Assert.True((await march.BoundingBoxAsync())!.Height >= 44); // a month to tap, as the table's figure
        await march.ClickAsync();
        await Expect(tab).ToHaveURLAsync(new System.Text.RegularExpressions.Regex($"movements\\?mes={Year}-03&categoria="));
    }

    private async Task<IPage> OpenWithAYearAsync(int width, int height)
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(width, height);
        await AYearAsync();
        await tab.GotoAsync($"/summary?anio={Year}");
        await Expect(tab.Locator(".summary-cards")).ToBeVisibleAsync();
        return tab;
    }

    // A past year, every month closed whatever today's date and the time zone the tests run in: 1.000.000 of income a
    // month, a fifth to each category; every rubro spends 100.000 (Hogar's) to 175.000 a month, and Ahorro puts away 150.000.
    private const int Year = 2024;

    private async Task AYearAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tree = services.GetRequiredService<CategoryTree>();
        List<Guid> categories = [];
        List<(Guid Rubro, decimal Amount)> rubros = [];
        foreach (var (name, at) in new[] { ("Hogar", 0), ("Comida", 1), ("Salidas", 2), ("Viajes", 3) })
        {
            var category = await tree.AddCategoryAsync(new(name, 0m), Ct);
            categories.Add(category.Id);
            var concept = await tree.AddConceptAsync(category.Id, $"{name} fijo", Ct);
            rubros.Add(((await tree.AddRubroAsync(concept.Id, $"{name} A", Ct)).Id, 100_000m + at * 25_000m));
            rubros.Add(((await tree.AddRubroAsync(concept.Id, $"{name} B", Ct)).Id, 100_000m + at * 25_000m));
        }

        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var account = await tree.AddRubroAsync((await tree.AddConceptAsync(savings.Id, "Cuenta", Ct)).Id, "Mensual", Ct);
        await services.GetRequiredService<Allocations>().SetAsync(new(Year, 1, 1), [.. categories.Append(savings.Id).Select(c => (c, 0.2m))], Ct);
        await using var db = App.Db();
        var ana = (await db.Members.SingleAsync(Ct)).Id;
        var ledger = services.GetRequiredService<MovementLedger>();
        for (var m = 1; m <= 12; m++)
        {
            var month = new DateOnly(Year, m, 1);
            await services.GetRequiredService<IncomeEntries>().AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, month, 1_000_000m, null), ana, Ct);
            foreach (var (rubro, amount) in rubros)
            {
                await ledger.AddAsync(Guid.CreateVersion7(), new(rubro, month, amount, null, null), ana, Ct);
            }

            await ledger.AddAsync(Guid.CreateVersion7(), new(account.Id, month, 150_000m, null, null), ana, Ct);
        }
    }
}
