using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests.Budgeting;

/// <summary>The monthly view (#26), each test on a fresh database. Names and amounts are made up (D12).</summary>
public class MonthOverviewTests(PostgresFixture postgres)
{
    private static readonly DateOnly October = new(2026, 10, 1);
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateOnly January = new(2027, 1, 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_saved_budget_there_is_only_the_months_income()
    {
        await using var db = await FreshAsync();
        await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        await TestData.SavedIncomeAsync(db, new(2026, 12, 15), 4_000_000m, Ct);

        var month = await new MonthOverview(db).MonthAsync(December, Ct);

        Assert.Equal((December, (DateOnly?)null, 4_000_000m), (month.Month, month.BudgetStartsOn, month.Income));
        Assert.Empty(month.Categories);
    }

    [Fact]
    public async Task A_month_before_the_budget_starts_says_when_it_starts()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        await SharesAsync(db, December, (food, 1m));
        await TestData.SavedIncomeAsync(db, new(2026, 11, 15), 3_000_000m, Ct);

        var month = await new MonthOverview(db).MonthAsync(November, Ct);

        Assert.Equal(((DateOnly?)December, 3_000_000m), (month.BudgetStartsOn, month.Income));
        Assert.Empty(month.Categories);
    }

    [Fact]
    public async Task The_carry_over_runs_from_the_opening_balance_at_the_first_saved_month_with_the_shares_in_force()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct, opening: 100_000m);
        var home = await TestData.SavedCategoryAsync(db, "Hogar", 1, Ct, opening: -50_000m);
        var (market, rent) = (await RubroAsync(db, food, "Mercado", "Supermercado"), await RubroAsync(db, home, "Vivienda", "Arriendo"));
        await SharesAsync(db, October, (food, 0.4m), (home, 0.6m));
        await SharesAsync(db, December, (food, 0.5m), (home, 0.5m));
        await TestData.SavedIncomeAsync(db, new(2026, 9, 30), 9_999_999m, Ct);    // before the budget starts: not carried
        await MovementAsync(db, market, new(2026, 9, 30), 9_999m);
        await TestData.SavedIncomeAsync(db, new(2026, 10, 1), 1_000_000m, Ct);
        await TestData.SavedIncomeAsync(db, new(2026, 10, 31), 1_000_000m, Ct);
        await MovementAsync(db, market, new(2026, 10, 5), 700_000m);  // October: 800,000 + 100,000 − 700,000 = 200,000
        await TestData.SavedIncomeAsync(db, new(2026, 11, 20), 1_500_000m, Ct);          // November follows October's shares
        await MovementAsync(db, market, new(2026, 11, 2), 900_000m);
        await MovementAsync(db, market, new(2026, 11, 3), -100_000m);  // a refund: 600,000 + 200,000 − 800,000 = 0
        await MovementAsync(db, rent, new(2026, 11, 1), 1_000_000m);
        await TestData.SavedIncomeAsync(db, new(2026, 12, 1), 2_000_000m, Ct);
        await MovementAsync(db, market, new(2026, 12, 31), 1_250_000m); // December: 1,000,000 + 0 − 1,250,000 = −250,000
        await MovementAsync(db, market, new(2027, 1, 1), 5m);           // January's: not counted

        var month = await new MonthOverview(db).MonthAsync(December, Ct);

        Assert.Equal(((DateOnly?)October, 2_000_000m), (month.BudgetStartsOn, month.Income));
        Assert.Equal(
            [
                ("Comida", false, 0.5m, 1_000_000m, 0m, 1_000_000m, 1_250_000m, -250_000m),
                // Hogar: October 1,200,000 − 50,000 = 1,150,000; November 900,000 − 1,000,000 → 1,050,000; December 1,000,000 more.
                ("Hogar", false, 0.5m, 1_000_000m, 1_050_000m, 2_050_000m, 0m, 2_050_000m),
            ],
            month.Categories.Select(c => (c.Name, c.Archived, c.Share, c.Target, c.CarryIn, c.Available, c.Spent, c.Remaining)));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task The_first_month_carries_in_the_opening_balance_and_the_carry_over_crosses_the_year()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct, opening: 75_000m);
        await SharesAsync(db, December, (food, 1m));
        await TestData.SavedIncomeAsync(db, new(2026, 12, 10), 1_000_000.15m, Ct);
        await TestData.SavedIncomeAsync(db, new(2027, 12, 10), 300_000m, Ct);  // the same month a year later: kept apart from December 2026
        var market = await RubroAsync(db, food, "Mercado", "Supermercado");
        await MovementAsync(db, market, new(2027, 2, 1), 75_000.15m);
        await MovementAsync(db, market, new(2027, 12, 1), 100_000m);

        var overview = new MonthOverview(db);
        var december = Assert.Single((await overview.MonthAsync(December, Ct)).Categories);
        var january = Assert.Single((await overview.MonthAsync(January, Ct)).Categories);
        var nextDecember = Assert.Single((await overview.MonthAsync(new(2027, 12, 1), Ct)).Categories);

        Assert.Equal((1_000_000.15m, 75_000m, 1_075_000.15m), (december.Target, december.CarryIn, december.Remaining));
        Assert.Equal((0m, 1_075_000.15m, 1_075_000.15m), (january.Target, january.CarryIn, january.Remaining)); // no income yet: nothing new to spend
        Assert.Equal((300_000m, 1_000_000m, 100_000m, 1_200_000m), (nextDecember.Target, nextDecember.CarryIn, nextDecember.Spent, nextDecember.Remaining));
    }

    [Fact]
    public async Task Targets_are_rounded_to_the_cent_before_they_are_carried()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        await SharesAsync(db, November, (food, 0.3333m));
        await TestData.SavedIncomeAsync(db, new(2026, 11, 10), 1_000_000.15m, Ct); // 333,300.049995 → 333,300.05
        await TestData.SavedIncomeAsync(db, new(2026, 12, 10), 1_000_000.15m, Ct);

        var december = Assert.Single((await new MonthOverview(db).MonthAsync(December, Ct)).Categories);

        Assert.Equal((333_300.05m, 333_300.05m, 666_600.10m), (december.Target, december.CarryIn, december.Remaining));
    }

    [Fact]
    public async Task A_category_without_a_share_spends_from_its_balance()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        var trips = await TestData.SavedCategoryAsync(db, "Viajes", 1, Ct, opening: 500_000m);
        await SharesAsync(db, December, (food, 1m));
        await TestData.SavedIncomeAsync(db, new(2026, 12, 10), 1_000_000m, Ct);
        await MovementAsync(db, await RubroAsync(db, trips, "Pasajes", "Avión"), new(2026, 12, 11), 300_000m);

        var month = await new MonthOverview(db).MonthAsync(December, Ct);

        Assert.Equal([("Comida", 1m, 1_000_000m, 1_000_000m), ("Viajes", 0m, 0m, 200_000m)], month.Categories.Select(c => (c.Name, c.Share, c.Target, c.Remaining)));
    }

    [Fact]
    public async Task Each_category_comes_with_its_colour_and_kind()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        var savings = await TestData.SavedCategoryAsync(db, "Ahorros", 1, Ct);
        await db.Categories.Where(c => c.Id == savings).ExecuteUpdateAsync(set => set.SetProperty(c => c.Color, "#B69CFF").SetProperty(c => c.Kind, CategoryKind.Savings), Ct);
        await SharesAsync(db, December, (food, 0.8m), (savings, 0.2m));

        var month = await new MonthOverview(db).MonthAsync(December, Ct);

        Assert.Equal([("Comida", "#5BD46A", CategoryKind.Spending), ("Ahorros", "#B69CFF", CategoryKind.Savings)], month.Categories.Select(c => (c.Name, c.Color, c.Kind)));
    }

    [Fact]
    public async Task A_category_is_listed_from_the_first_month_it_holds_anything_and_every_month_after()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        await TestData.SavedCategoryAsync(db, "Reserva", 1, Ct, opening: 500_000m);   // a balance from the start
        var trips = await TestData.SavedCategoryAsync(db, "Viajes", 2, Ct);           // its first share in December
        var gifts = await TestData.SavedCategoryAsync(db, "Regalos", 3, Ct);          // a share in October only
        var health = await TestData.SavedCategoryAsync(db, "Salud", 4, Ct);           // movements in November, no share
        await TestData.SavedCategoryAsync(db, "Nueva", 5, Ct);                        // nothing yet
        await SharesAsync(db, October, (food, 0.9m), (gifts, 0.1m));
        await SharesAsync(db, November, (food, 1m));
        await SharesAsync(db, December, (food, 0.9m), (trips, 0.1m));
        await MovementAsync(db, await RubroAsync(db, health, "Médico", "Consultas"), new(2026, 11, 20), 80_000m);

        var overview = new MonthOverview(db);
        string[] Names(Contracts.Budgeting.MonthOverviewResponse m) => [.. m.Categories.Select(c => c.Name)];

        Assert.Equal(["Comida", "Reserva", "Regalos"], Names(await overview.MonthAsync(October, Ct)));
        Assert.Equal(["Comida", "Reserva", "Regalos", "Salud"], Names(await overview.MonthAsync(November, Ct))); // Regalos stays
        var december = await overview.MonthAsync(December, Ct);
        Assert.Equal(["Comida", "Reserva", "Viajes", "Regalos", "Salud"], Names(december));
        Assert.Equal((500_000m, -80_000m), (december.Categories[1].Remaining, december.Categories[4].Remaining));
    }

    [Fact]
    public async Task Moving_a_concept_to_another_category_moves_what_it_spent_and_so_the_balance()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        var home = await TestData.SavedCategoryAsync(db, "Hogar", 1, Ct);
        var market = await RubroAsync(db, food, "Mercado", "Supermercado");
        await SharesAsync(db, October, (food, 0.5m), (home, 0.5m));
        await TestData.SavedIncomeAsync(db, new(2026, 10, 1), 1_000_000m, Ct);
        await MovementAsync(db, market, new(2026, 10, 2), 100_000m);
        await MovementAsync(db, market, new(2026, 11, 2), 50_000m);
        var overview = new MonthOverview(db);
        var before = await overview.MonthAsync(December, Ct);

        await db.Concepts.Where(c => c.CategoryId == food).ExecuteUpdateAsync(set => set.SetProperty(c => c.CategoryId, home), Ct);
        var after = await overview.MonthAsync(December, Ct);

        Assert.Equal([("Comida", 350_000m), ("Hogar", 500_000m)], before.Categories.Select(c => (c.Name, c.Remaining)));
        Assert.Equal([("Comida", 500_000m), ("Hogar", 350_000m)], after.Categories.Select(c => (c.Name, c.Remaining)));
    }

    [Fact]
    public async Task Archived_categories_show_after_the_active_ones_while_they_have_a_balance_or_spending()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 3, Ct);
        await TestData.SavedCategoryAsync(db, "Viejo con saldo", 0, Ct, opening: 20_000m, archived: true);
        await TestData.SavedCategoryAsync(db, "Viejo sin saldo", 1, Ct, archived: true);
        await TestData.SavedCategoryAsync(db, "Viejo sobregirado", 4, Ct, opening: -30_000m, archived: true); // overspent: its debt stays in sight
        var spent = await TestData.SavedCategoryAsync(db, "Viejo gastado", 2, Ct, archived: true);
        await MovementAsync(db, await RubroAsync(db, spent, "Varios", "Otros", archived: true), new(2026, 12, 3), 10_000m);
        await MovementAsync(db, await RubroAsync(db, spent, "Varios", "Reembolso", archived: true), new(2026, 12, 4), -10_000m); // nets to 0, and leaves 0
        await SharesAsync(db, December, (food, 1m));

        var month = await new MonthOverview(db).MonthAsync(December, Ct);

        Assert.Equal(
            [("Comida", false, 0m), ("Viejo con saldo", true, 20_000m), ("Viejo gastado", true, 0m), ("Viejo sobregirado", true, -30_000m)],
            month.Categories.Select(c => (c.Name, c.Archived, c.Remaining)));
    }

    [Fact]
    public async Task Where_it_was_spent_lists_the_months_concepts_and_rubros_in_the_familys_order()
    {
        await using var db = await FreshAsync();
        var food = await TestData.SavedCategoryAsync(db, "Comida", 0, Ct);
        var home = await TestData.SavedCategoryAsync(db, "Hogar", 1, Ct);
        var (plaza, market) = (await RubroAsync(db, food, "Mercado", "Plaza", conceptOrder: 1, order: 1), await RubroAsync(db, food, "Mercado", "Supermercado", conceptOrder: 1, order: 0));
        var lunch = await RubroAsync(db, food, "Restaurantes", "Almuerzos", conceptOrder: 0);
        await RubroAsync(db, food, "Mercado", "Panadería", conceptOrder: 1); // nothing this month: not listed
        var rent = await RubroAsync(db, home, "Vivienda", "Arriendo");
        var bakery = await RubroAsync(db, food, "Mercado", "Pastelería", conceptOrder: 1, order: 2, archived: true); // archived since, under an active category
        await SharesAsync(db, December, (food, 1m));
        await MovementAsync(db, market, new(2026, 12, 1), 45_000m);
        await MovementAsync(db, market, new(2026, 12, 2), 12_000m);
        await MovementAsync(db, plaza, new(2026, 12, 2), 8_000m);
        await MovementAsync(db, plaza, new(2026, 12, 3), -8_000m);   // a refund nets it to 0: still listed, it had movements
        await MovementAsync(db, lunch, new(2026, 12, 5), 23_000m);
        await MovementAsync(db, lunch, new(2026, 11, 30), 99_000m);  // November's
        await MovementAsync(db, rent, new(2026, 12, 1), 1_000_000m);
        await MovementAsync(db, bakery, new(2026, 12, 6), 5_000m);

        var month = await new MonthOverview(db).MonthAsync(December, Ct);

        var (comida, hogar) = (month.Categories[0], month.Categories[1]);
        Assert.Equal([("Restaurantes", 23_000m), ("Mercado", 62_000m)], comida.Concepts.Select(c => (c.Name, c.Spent)));
        Assert.Equal([("Almuerzos", 23_000m), ("Supermercado", 57_000m), ("Plaza", 0m), ("Pastelería", 5_000m)], comida.Concepts.SelectMany(c => c.Rubros).Select(r => (r.Name, r.Spent)));
        Assert.Equal(85_000m, comida.Spent);
        Assert.Equal([("Vivienda", "Arriendo", 1_000_000m)], hogar.Concepts.SelectMany(c => c.Rubros.Select(r => (c.Name, r.Name, r.Spent))));
        Assert.Equal((plaza, market), (comida.Concepts[1].Rubros[1].RubroId, comida.Concepts[1].Rubros[0].RubroId));
    }

    [Fact]
    public async Task A_month_is_named_by_its_first_day()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new MonthOverview(db).MonthAsync(new(2026, 12, 2), Ct));
    }

    /// <summary>A rubro under a concept of the category, the concept made if it isn't there.</summary>
    private static async Task<Guid> RubroAsync(BudgetDbContext db, Guid category, string concept, string name, int conceptOrder = 0, int order = 0, bool archived = false)
    {
        var parent = await db.Concepts.SingleOrDefaultAsync(c => c.CategoryId == category && c.Name == concept, Ct)
            ?? db.Concepts.Add(new Concept { CategoryId = category, Name = concept, SortOrder = conceptOrder }).Entity;
        var rubro = new Rubro { Concept = parent, Name = name, SortOrder = order, ArchivedAt = archived ? DateTimeOffset.UtcNow : null };
        db.Rubros.Add(rubro);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return rubro.Id;
    }

    private static async Task SharesAsync(BudgetDbContext db, DateOnly month, params (Guid Category, decimal Share)[] shares)
    {
        db.BudgetAllocations.AddRange(shares.Select(s => new BudgetAllocation { Month = month, CategoryId = s.Category, Share = s.Share }));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private static async Task MovementAsync(BudgetDbContext db, Guid rubro, DateOnly occurred, decimal amount)
    {
        db.Movements.Add(new Movement { RubroId = rubro, OccurredOn = occurred, Amount = amount, CreatedBy = await MemberAsync(db), CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private static async Task<Guid> MemberAsync(BudgetDbContext db) =>
        await db.Members.Select(m => (Guid?)m.Id).FirstOrDefaultAsync(Ct) ?? await TestData.SavedMemberAsync(db, Ct);

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
