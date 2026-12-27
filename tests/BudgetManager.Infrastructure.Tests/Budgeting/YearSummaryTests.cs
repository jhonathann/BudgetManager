using BudgetManager.Domain.Categories;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests.Budgeting;

/// <summary>«Resumen»'s year view (D34, #153), each test on a fresh database. Names and amounts are made up (D12).</summary>
public class YearSummaryTests(PostgresFixture postgres)
{
    private static readonly DateOnly March = new(2026, 3, 1);
    private static readonly DateOnly July = new(2026, 7, 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static decimal[] Months(params (int Month, decimal Amount)[] amounts)
    {
        var months = new decimal[12];
        foreach (var (month, amount) in amounts)
        {
            months[month - 1] = amount;
        }

        return months;
    }

    [Fact]
    public async Task Each_month_has_its_income_and_each_category_its_target_without_carry_over_and_its_spending()
    {
        await using var db = await FreshAsync();
        var home = await TestData.SavedCategoryAsync(db, "Hogar", 0, Ct, opening: 900_000m); // never part of a target
        var outings = await TestData.SavedCategoryAsync(db, "Salidas", 1, Ct);
        var market = await TestData.SavedRubroAsync(db, home, "Alimentación", "Mercado", Ct);
        var dinners = await TestData.SavedRubroAsync(db, outings, "Comidas", "Restaurantes", Ct);
        await TestData.SavedSharesAsync(db, March, Ct, (home, 0.6m), (outings, 0.4m));
        await TestData.SavedSharesAsync(db, July, Ct, (home, 0.5m), (outings, 0.5m));
        await TestData.SavedIncomeAsync(db, new(2026, 1, 20), 1_000_000m, Ct);   // before the budget starts: no target
        await TestData.SavedIncomeAsync(db, new(2026, 3, 1), 1_500_000m, Ct);
        await TestData.SavedIncomeAsync(db, new(2026, 3, 31), 500_000m, Ct);
        await TestData.SavedIncomeAsync(db, new(2026, 5, 10), 1_000_000m, Ct);   // May follows March's shares
        await TestData.SavedSharesAsync(db, new(2027, 1, 1), Ct, (home, 1m));    // next year's: changes nothing here
        await TestData.SavedIncomeAsync(db, new(2026, 7, 15), 3_000_000.15m, Ct);  // half a cent: rounded up
        await TestData.SavedIncomeAsync(db, new(2025, 12, 31), 7m, Ct);             // other years: not counted
        await TestData.SavedIncomeAsync(db, new(2027, 1, 1), 7m, Ct);
        await TestData.SavedMovementAsync(db, market, new(2026, 1, 10), 100_000m, Ct); // spending before the start still counts
        await TestData.SavedMovementAsync(db, market, new(2026, 3, 5), 500_000m, Ct);
        await TestData.SavedMovementAsync(db, market, new(2026, 3, 6), -50_000m, Ct);  // a refund
        await TestData.SavedMovementAsync(db, dinners, new(2026, 7, 31), 200_000m, Ct);
        await TestData.SavedMovementAsync(db, dinners, new(2025, 12, 31), 9m, Ct);
        await TestData.SavedMovementAsync(db, dinners, new(2027, 1, 1), 9m, Ct);

        var year = await new YearSummary(db).YearAsync(2026, Ct);

        Assert.Equal((2026, (DateOnly?)March), (year.Year, year.BudgetStartsOn));
        Assert.Equal(Months((1, 1_000_000m), (3, 2_000_000m), (5, 1_000_000m), (7, 3_000_000.15m)), year.Income);
        Assert.Equal(["Hogar", "Salidas"], year.Categories.Select(c => c.Name));
        var (hogar, salidas) = (year.Categories[0], year.Categories[1]);
        Assert.Equal(Months((3, 1_200_000m), (5, 600_000m), (7, 1_500_000.08m)), hogar.Targets);
        Assert.Equal(Months((3, 800_000m), (5, 400_000m), (7, 1_500_000.08m)), salidas.Targets);
        Assert.Equal(Months((1, 100_000m), (3, 450_000m)), hogar.Spent);
        Assert.Equal(Months((7, 200_000m)), salidas.Spent);
        // What was left at each month's end, carried on from the start (Hogar's opening balance included); none before it.
        Assert.Equal([0m, 0m, 1_650_000m, 1_650_000m, 2_250_000m, 2_250_000m, 3_750_000.08m, 3_750_000.08m, 3_750_000.08m, 3_750_000.08m, 3_750_000.08m, 3_750_000.08m], hogar.Remaining);
        Assert.Equal([0m, 0m, 800_000m, 800_000m, 1_200_000m, 1_200_000m, 2_500_000.08m, 2_500_000.08m, 2_500_000.08m, 2_500_000.08m, 2_500_000.08m, 2_500_000.08m], salidas.Remaining);
        var concept = Assert.Single(hogar.Concepts);
        Assert.Equal(("Alimentación", false), (concept.Name, concept.Archived));
        Assert.Equal(hogar.Spent, concept.Spent);
        Assert.Equal([("Mercado", false)], concept.Rubros.Select(r => (r.Name, r.Archived)));
        Assert.Equal(hogar.Spent, concept.Rubros[0].Spent);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Each_category_comes_with_its_colour_kind_and_concepts_and_rubros_in_the_familys_order()
    {
        await using var db = await FreshAsync();
        var savings = await TestData.SavedCategoryAsync(db, "Ahorro", 0, Ct);
        await db.Categories.Where(c => c.Id == savings).ExecuteUpdateAsync(c => c.SetProperty(x => x.Color, "#5BD46A").SetProperty(x => x.Kind, CategoryKind.Savings), Ct);
        var monthly = await TestData.SavedRubroAsync(db, savings, "Mensual", "Cuenta", Ct, conceptOrder: 1, order: 1);
        var trips = await TestData.SavedRubroAsync(db, savings, "Mensual", "Viajes", Ct, conceptOrder: 1, order: 0);
        var old = await TestData.SavedRubroAsync(db, savings, "Mensual", "Cuenta", Ct, conceptOrder: 1, order: 2, archived: true); // a look-alike, archived
        var bonus = await TestData.SavedRubroAsync(db, savings, "Extra", "Prima", Ct, conceptOrder: 0);
        await TestData.SavedRubroAsync(db, savings, "Extra", "Sin movimientos", Ct, conceptOrder: 0, order: 1);
        await TestData.SavedRubroAsync(db, savings, "Vacío", "Nada", Ct, conceptOrder: 2); // a concept with no movements: left out
        await db.Concepts.Where(c => c.Name == "Extra").ExecuteUpdateAsync(c => c.SetProperty(x => x.ArchivedAt, DateTimeOffset.UtcNow), Ct);
        foreach (var (rubro, amount) in new[] { (monthly, 1_000m), (trips, 2_000m), (old, 3_000m), (bonus, 4_000m) })
        {
            await TestData.SavedMovementAsync(db, rubro, new(2026, 6, 1), amount, Ct);
        }

        var category = Assert.Single((await new YearSummary(db).YearAsync(2026, Ct)).Categories);

        Assert.Equal(("#5BD46A", CategoryKind.Savings, false), (category.Color, category.Kind, category.Archived));
        var conceptIds = await db.Concepts.Where(c => c.Name == "Extra" || c.Name == "Mensual").ToDictionaryAsync(c => c.Name, c => c.Id, Ct);
        Assert.Equal(
            [(conceptIds["Extra"], "Extra", true, 4_000m), (conceptIds["Mensual"], "Mensual", false, 6_000m)],
            category.Concepts.Select(c => (c.ConceptId, c.Name, c.Archived, c.Spent[5])));
        Assert.Equal(
            [(bonus, "Prima", false, 4_000m), (trips, "Viajes", false, 2_000m), (monthly, "Cuenta", false, 1_000m), (old, "Cuenta", true, 3_000m)],
            category.Concepts.SelectMany(c => c.Rubros).Select(r => (r.RubroId, r.Name, r.Archived, r.Spent[5])));
        Assert.Equal(Months((6, 10_000m)), category.Spent);
    }

    [Fact]
    public async Task The_year_lists_the_categories_with_a_share_or_movements_in_it_active_ones_first()
    {
        await using var db = await FreshAsync();
        var gone = await TestData.SavedCategoryAsync(db, "Antigua", 0, Ct, archived: true);
        var planned = await TestData.SavedCategoryAsync(db, "Con meta", 1, Ct);
        var quiet = await TestData.SavedCategoryAsync(db, "Sin nada", 2, Ct, opening: 50_000m);
        var lastYear = await TestData.SavedCategoryAsync(db, "Del año pasado", 3, Ct);
        var spent = await TestData.SavedCategoryAsync(db, "Con gastos", 4, Ct);
        await TestData.SavedSharesAsync(db, new(2025, 6, 1), Ct, (lastYear, 0m), (planned, 1m));
        await TestData.SavedMovementAsync(db, await TestData.SavedRubroAsync(db, gone, "Varios", "Viejo", Ct), new(2026, 2, 1), 10m, Ct);
        await TestData.SavedMovementAsync(db, await TestData.SavedRubroAsync(db, lastYear, "Varios", "Pasado", Ct), new(2025, 12, 1), 10m, Ct);
        var bought = await TestData.SavedRubroAsync(db, spent, "Varios", "Gasto", Ct);
        await TestData.SavedMovementAsync(db, bought, new(2026, 12, 30), 10m, Ct);
        await TestData.SavedMovementAsync(db, bought, new(2026, 12, 31), -10m, Ct); // refunded: nets to nothing, still movements
        await TestData.SavedRubroAsync(db, quiet, "Varios", "Nada", Ct);

        var year = await new YearSummary(db).YearAsync(2026, Ct);

        Assert.Equal([("Con meta", false), ("Con gastos", false), ("Antigua", true)], year.Categories.Select(c => (c.Name, c.Archived)));
        Assert.Empty(year.Categories[0].Concepts); // its share, carried in from 2025, lists it; no spending
    }

    [Fact]
    public async Task What_was_left_carries_on_from_a_budget_that_started_in_an_earlier_year()
    {
        await using var db = await FreshAsync();
        var home = await TestData.SavedCategoryAsync(db, "Hogar", 0, Ct, opening: 100_000m);
        var market = await TestData.SavedRubroAsync(db, home, "Alimentación", "Mercado", Ct);
        await TestData.SavedSharesAsync(db, new(2025, 11, 1), Ct, (home, 1m));
        await TestData.SavedIncomeAsync(db, new(2025, 11, 5), 1_000_000m, Ct);
        await TestData.SavedMovementAsync(db, market, new(2025, 10, 31), 5_000_000m, Ct); // before the start: never carried
        await TestData.SavedMovementAsync(db, market, new(2025, 12, 20), 1_600_000m, Ct); // December 2025 ends 500.000 short
        await TestData.SavedIncomeAsync(db, new(2026, 2, 1), 200_000m, Ct);
        await TestData.SavedMovementAsync(db, market, new(2026, 3, 2), 50_000m, Ct);

        var hogar = Assert.Single((await new YearSummary(db).YearAsync(2026, Ct)).Categories);

        Assert.Equal(Months((3, 50_000m)), hogar.Spent); // 2025's spending isn't the year's
        Assert.Equal([-500_000m, -300_000m, -350_000m, -350_000m, -350_000m, -350_000m, -350_000m, -350_000m, -350_000m, -350_000m, -350_000m, -350_000m], hogar.Remaining);
    }

    [Fact]
    public async Task Without_a_saved_budget_the_year_has_spending_and_no_targets()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        await TestData.SavedIncomeAsync(db, new(2026, 5, 2), 1_000_000m, Ct);
        await TestData.SavedMovementAsync(db, await TestData.SavedRubroAsync(db, food, "Mercado", "Supermercado", Ct), new(2026, 5, 3), 80_000m, Ct);

        var year = await new YearSummary(db).YearAsync(2026, Ct);

        Assert.Null(year.BudgetStartsOn);
        var category = Assert.Single(year.Categories);
        Assert.Equal(new decimal[12], category.Targets);
        Assert.Equal(Months((5, 80_000m)), category.Spent);
        Assert.Equal(new decimal[12], category.Remaining); // no budget, nothing carried
    }

    [Fact]
    public async Task Spending_counts_under_each_rubros_current_category()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        var home = await TestData.SavedCategoryAsync(db, "Hogar", 1, Ct);
        var rubro = await TestData.SavedRubroAsync(db, food, "Aseo", "Detergente", Ct);
        await TestData.SavedMovementAsync(db, rubro, new(2026, 4, 1), 30_000m, Ct);
        await db.Concepts.Where(c => c.Name == "Aseo").ExecuteUpdateAsync(c => c.SetProperty(x => x.CategoryId, home), Ct); // moved since

        var category = Assert.Single((await new YearSummary(db).YearAsync(2026, Ct)).Categories);

        Assert.Equal(("Hogar", 30_000m), (category.Name, category.Spent.Sum()));
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
