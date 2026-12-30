using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Wealth;

/// <summary>The savings split's calculations (D35, #183), each test on a fresh database. Names and amounts are made up (D12).</summary>
public class SplitCalculationsTests(PostgresFixture postgres)
{
    private static readonly DateOnly December = new(2026, 12, 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 3, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task A_calculation_splits_by_the_returns_of_the_accounts_that_share_and_is_kept()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        var fund = await SavedFundAsync(db, "Fondo", 1_100m);
        var same = await SavedFundAsync(db, "Gemelo", 1_100m, "Banco");
        await SavedFundAsync(db, "Fijo", 1_500m, "Aseguradora", fixedOne: 300m); // its own contribution
        await SavedFundAsync(db, "Cerrado", 1_500m, "Otro", archived: true);
        await SavedFundAsync(db, "Perdedor", 900m, "Tercero");
        await TestData.SavedAccountAsync(db, "Caja", AccountKind.Cash, Ct);
        var id = Guid.CreateVersion7();

        var (calculated, created) = await Splits(db).CalculateAsync(id, December, 1_001.90m, ana, Ct);
        var month = await Splits(db).MonthAsync(December, Ct);

        Assert.True(created);
        Assert.Equal((id, ana, _time.GetUtcNow()), (calculated.Id, calculated.CalculatedBy, calculated.CalculatedAt));
        Assert.Equal([(same, 501m), (fund, 500m)], calculated.Parts.Select(p => (p.AccountId, p.Amount)).OrderByDescending(p => p.Amount)); // whole pesos, the one left to the first institution
        Assert.Equivalent(calculated, Assert.Single(month), strict: true);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Balances_noted_later_don_t_change_it_and_the_month_s_last_one_comes_first()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        var zeta = await TestData.SavedMemberAsync(db, Ct, "Zeta");
        var fund = await SavedFundAsync(db, "Fondo", 1_100m);
        var other = await SavedFundAsync(db, "Otro", 1_100m, "Banco");
        var (first, _) = await Splits(db).CalculateAsync(Guid.CreateVersion7(), December, 1_000m, ana, Ct);
        await TestData.SavedAccountEntryAsync(db, other, new(2026, 12, 11), 800m, 0m, Ct); // it loses now
        _time.Advance(TimeSpan.FromHours(1));
        var (second, _) = await Splits(db).CalculateAsync(Guid.CreateVersion7(), December, 1_000m, zeta, Ct);
        await Splits(db).CalculateAsync(Guid.CreateVersion7(), new(2026, 11, 1), 500m, ana, Ct); // another month's

        var month = await Splits(db).MonthAsync(December, Ct);

        Assert.Equal([(second.Id, zeta), (first.Id, ana)], month.Select(c => (c.Id, c.CalculatedBy)));
        Assert.Equal([(fund, 1_000m)], month[0].Parts.Select(p => (p.AccountId, p.Amount)));
        Assert.Equal([500m, 500m], month[1].Parts.Select(p => p.Amount));
        Assert.Empty(await Splits(db).MonthAsync(new(2026, 10, 1), Ct));
    }

    [Fact]
    public async Task A_part_says_the_day_its_contribution_was_noted()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        var missing = await SavedFundAsync(db, "Falta", 1_100m);
        var noted = await SavedFundAsync(db, "Hecho", 1_100m, "Banco");
        await TestData.SavedAccountEntryAsync(db, missing, new(2026, 11, 30), 1_050m, 50m, Ct); // another month's
        await TestData.SavedAccountEntryAsync(db, missing, new(2027, 1, 1), 1_100m, 50m, Ct);

        var (calculated, _) = await Splits(db).CalculateAsync(Guid.CreateVersion7(), December, 1_000m, ana, Ct);

        Assert.All(calculated.Parts, p => Assert.Null(p.NotedOn));

        await TestData.SavedAccountEntryAsync(db, noted, new(2026, 12, 9), 1_100m, 400m, Ct); // dated before the calculation: counts too
        var month = Assert.Single(await Splits(db).MonthAsync(December, Ct));

        Assert.Equal(new Dictionary<Guid, DateOnly?> { [missing] = null, [noted] = new(2026, 12, 9) }, month.Parts.ToDictionary(p => p.AccountId, p => p.NotedOn));
    }

    [Fact]
    public async Task A_retry_answers_with_the_one_kept_and_its_id_with_another_month_or_amount_is_refused()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        var fund = await SavedFundAsync(db, "Fondo", 1_100m);
        var id = Guid.CreateVersion7();
        var (first, _) = await Splits(db).CalculateAsync(id, December, 1_000.50m, ana, Ct);
        await TestData.SavedAccountEntryAsync(db, fund, new(2026, 12, 11), 100m, 0m, Ct); // nobody would get a part now
        _time.Advance(TimeSpan.FromMinutes(1));

        var (again, created) = await Splits(db).CalculateAsync(id, December, 1_000.50m, ana, Ct);
        var amount = await Assert.ThrowsAsync<ConflictException>(() => Splits(db).CalculateAsync(id, December, 999m, ana, Ct));
        var month = await Assert.ThrowsAsync<ConflictException>(() => Splits(db).CalculateAsync(id, new(2026, 11, 1), 1_000.50m, ana, Ct));

        Assert.False(created);
        Assert.Equivalent(first, again, strict: true);
        Assert.Equal(("id", "id"), (amount.Field, month.Field));
        Assert.Equal(1, await db.SplitCalculations.CountAsync(Ct));
    }

    [Fact]
    public async Task Two_sends_of_the_same_calculation_at_once_keep_one()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var ana = await TestData.SavedMemberAsync(db, Ct);
        var fund = await SavedFundAsync(db, "Fondo", 1_100m);
        var id = Guid.CreateVersion7();

        // The other send in progress: its row is inserted, not committed yet.
        await using var otherDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var other = await otherDb.Database.BeginTransactionAsync(Ct);
        otherDb.SplitCalculations.Add(new SplitCalculation
        {
            Id = id,
            Month = December,
            CalculatedBy = ana,
            CalculatedAt = _time.GetUtcNow(),
            Parts = { new SplitPart { AccountId = fund, Amount = 1_000m } },
        });
        await otherDb.SaveChangesAsync(Ct);

        var send = Splits(db).CalculateAsync(id, December, 1_000m, ana, Ct);
        try
        {
            await PostgresFixture.WaitUntilBlockedAsync(database, "INSERT INTO split_calculations", Ct);
        }
        finally
        {
            await other.CommitAsync(Ct);
        }

        var (calculated, created) = await send;
        Assert.False(created);
        Assert.Equal([(fund, 1_000m)], calculated.Parts.Select(p => (p.AccountId, p.Amount)));
        Assert.Equal(1, await db.SplitCalculations.CountAsync(Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task With_nobody_to_split_between_it_is_refused_and_nothing_is_kept()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        await SavedFundAsync(db, "Perdedor", 900m);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Splits(db).CalculateAsync(Guid.CreateVersion7(), December, 1_000m, ana, Ct));

        Assert.Equal(("No account can get a part: none that shares the savings has a return above 0.", (string?)null), (refusal.Message, refusal.Field));
        Assert.Empty(await db.SplitCalculations.ToListAsync(Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData("0.99")]
    [InlineData("-5")]
    [InlineData("1.001")]
    public async Task The_amount_is_a_valid_one_of_at_least_a_peso(string amount)
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        await SavedFundAsync(db, "Fondo", 1_100m);
        var typed = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Splits(db).CalculateAsync(Guid.CreateVersion7(), December, typed, ana, Ct));
        var (peso, _) = await Splits(db).CalculateAsync(Guid.CreateVersion7(), December, 1m, ana, Ct);

        Assert.Equal("amount", refusal.Field);
        Assert.Equal(1m, Assert.Single(peso.Parts).Amount);
    }

    [Fact]
    public async Task Its_id_is_one_the_app_made_and_its_month_a_first_day()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Splits(db).CalculateAsync(Guid.NewGuid(), December, 1_000m, ana, Ct));

        Assert.Equal("id", refusal.Field);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Splits(db).CalculateAsync(Guid.CreateVersion7(), new(2026, 12, 2), 1_000m, ana, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Splits(db).MonthAsync(new(2026, 12, 2), Ct));
    }

    // A followed account with 1.000 put in a year ago, worth <paramref name="value"/> on 1 December.
    private static async Task<Guid> SavedFundAsync(BudgetDbContext db, string name, decimal value, string institution = "Fondora", decimal? fixedOne = null, bool archived = false)
    {
        var account = await TestData.SavedAccountAsync(db, name, AccountKind.Investment, Ct, institution, followed: true, archived: archived);
        await db.Accounts.Where(a => a.Id == account).ExecuteUpdateAsync(set => set.SetProperty(a => a.FixedMonthlyContribution, fixedOne), Ct);
        await TestData.SavedAccountEntryAsync(db, account, new(2025, 12, 1), 0m, 1_000m, Ct);
        await TestData.SavedAccountEntryAsync(db, account, new(2026, 12, 1), value, 0m, Ct);
        return account;
    }

    private SplitCalculations Splits(BudgetDbContext db) => new(db, _time);

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
