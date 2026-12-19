using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Budgeting;

/// <summary>Budget allocations (D17, #23), each test on a fresh database. Today is 19 December 2026; names and amounts are made up (D12).</summary>
public class AllocationsTests(PostgresFixture postgres)
{
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateOnly January = new(2027, 1, 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task A_month_before_any_saved_shares_lists_the_active_categories_at_0_with_its_income()
    {
        await using var db = await FreshAsync();
        var (food, home) = (await CategoryAsync(db, "Comida", 1), await CategoryAsync(db, "Hogar", 0));
        await CategoryAsync(db, "Viejo", 2, archived: true);
        await IncomeAsync(db, new(2026, 11, 30), 777m);     // November's
        await IncomeAsync(db, new(2026, 12, 1), 4_500_000m);
        await IncomeAsync(db, new(2026, 12, 31), 120_000.5m);
        await IncomeAsync(db, new(2027, 1, 1), 999m);       // January's

        var month = await Service(db).MonthAsync(December, Ct);

        Assert.Equal((December, (DateOnly?)null, 4_620_000.5m), (month.Month, month.SharesFrom, month.Income));
        Assert.Equal([(home, "Hogar", 0m), (food, "Comida", 0m)], month.Categories.Select(c => (c.CategoryId, c.Name, c.Share)));
    }

    [Fact]
    public async Task A_saved_month_has_its_own_shares_and_later_months_follow_it_until_saved()
    {
        await using var db = await FreshAsync();
        var (food, home) = (await CategoryAsync(db, "Comida", 0), await CategoryAsync(db, "Hogar", 1));
        var allocations = Service(db);

        await allocations.SetAsync(November, [(food, 0.6m), (home, 0.4m)], Ct);

        var october = await allocations.MonthAsync(new(2026, 10, 1), Ct);
        var december = await allocations.MonthAsync(December, Ct);
        Assert.Null(october.SharesFrom);
        Assert.Equal(November, december.SharesFrom);
        Assert.Equal([0.6m, 0.4m], december.Categories.Select(c => c.Share));

        await allocations.SetAsync(December, [(food, 0.5m), (home, 0.5m)], Ct);
        await allocations.SetAsync(November, [(food, 0.7m), (home, 0.3m)], Ct); // a correction: December keeps its own

        var january = await allocations.MonthAsync(January, Ct);
        Assert.Equal(December, january.SharesFrom);
        Assert.Equal([0.5m, 0.5m], january.Categories.Select(c => c.Share));
        Assert.Equal([0.7m, 0.3m], (await allocations.MonthAsync(November, Ct)).Categories.Select(c => c.Share));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Saving_replaces_the_months_own_shares_and_a_category_left_out_gets_0()
    {
        await using var db = await FreshAsync();
        var (food, home) = (await CategoryAsync(db, "Comida", 0), await CategoryAsync(db, "Hogar", 1));
        var allocations = Service(db);
        await allocations.SetAsync(November, [(food, 0.6m), (home, 0.4m)], Ct);

        await allocations.SetAsync(December, [(food, 1m)], Ct);

        var december = await allocations.MonthAsync(December, Ct);
        Assert.Equal(December, december.SharesFrom);
        Assert.Equal([1m, 0m], december.Categories.Select(c => c.Share));
        Assert.Equal(1, await db.BudgetAllocations.CountAsync(a => a.Month == December, Ct));
    }

    [Fact]
    public async Task A_month_saved_with_every_share_at_0_still_has_its_own()
    {
        await using var db = await FreshAsync();
        var food = await CategoryAsync(db, "Comida", 0);
        var allocations = Service(db);
        await allocations.SetAsync(November, [(food, 0.6m)], Ct);

        await allocations.SetAsync(December, [(food, 0m)], Ct);

        var december = await allocations.MonthAsync(December, Ct);
        Assert.Equal((December, 0m), (december.SharesFrom!.Value, december.Categories.Single().Share));
    }

    [Fact]
    public async Task A_category_added_after_a_saved_month_is_listed_at_0()
    {
        await using var db = await FreshAsync();
        var food = await CategoryAsync(db, "Comida", 0);
        var allocations = Service(db);
        await allocations.SetAsync(November, [(food, 1m)], Ct);
        await CategoryAsync(db, "Salud", 1);

        var november = await allocations.MonthAsync(November, Ct);
        var december = await allocations.MonthAsync(December, Ct);

        Assert.Equal([("Comida", 1m), ("Salud", 0m)], november.Categories.Select(c => (c.Name, c.Share)));
        Assert.Equal([("Comida", 1m), ("Salud", 0m)], december.Categories.Select(c => (c.Name, c.Share)));
    }

    [Fact]
    public async Task An_archived_category_keeps_its_share_or_drops_to_0_but_cant_get_another()
    {
        await using var db = await FreshAsync();
        var (food, old, gone) = (await CategoryAsync(db, "Comida", 0), await CategoryAsync(db, "Viejo", 1), await CategoryAsync(db, "Otro", 2));
        var allocations = Service(db);
        await allocations.SetAsync(November, [(food, 0.7m), (old, 0.3m), (gone, 0m)], Ct);
        await db.Categories.Where(c => c.Id == old || c.Id == gone).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow), Ct);

        var december = await allocations.MonthAsync(December, Ct);
        await allocations.SetAsync(December, [(food, 0.6m), (old, 0.3m)], Ct);                     // kept as it was
        var raised = await Assert.ThrowsAsync<ConflictException>(() => allocations.SetAsync(December, [(food, 0.5m), (old, 0.5m)], Ct));
        var given = await Assert.ThrowsAsync<ConflictException>(() => allocations.SetAsync(December, [(food, 0.6m), (old, 0.3m), (gone, 0.1m)], Ct));
        await allocations.SetAsync(January, [(food, 1m), (old, 0m)], Ct);                          // dropped to 0, its % handed on
        await allocations.SetAsync(November, [(food, 1m)], Ct);                                    // left out while it had 30 %: the same

        Assert.Equal([("Comida", false), ("Viejo", true)], december.Categories.Select(c => (c.Name, c.Archived))); // an archived one at 0 isn't listed
        Assert.Equal(("An archived category keeps the share it has, or drops to 0; it can't get another one.", "shares"), (raised.Message, raised.Field));
        Assert.Equal("shares", given.Field);
        Assert.Equal([0.6m, 0.3m], (await allocations.MonthAsync(December, Ct)).Categories.Select(c => c.Share));
        Assert.Equal([1m], (await allocations.MonthAsync(January, Ct)).Categories.Select(c => c.Share)); // no longer listed
        Assert.Equal([1m], (await allocations.MonthAsync(November, Ct)).Categories.Select(c => c.Share));
    }

    [Fact]
    public async Task An_archived_categorys_share_is_the_one_in_force_in_that_month()
    {
        await using var db = await FreshAsync();
        var (food, old) = (await CategoryAsync(db, "Comida", 0), await CategoryAsync(db, "Viejo", 1));
        var allocations = Service(db);
        await allocations.SetAsync(November, [(food, 0.7m), (old, 0.3m)], Ct);
        await allocations.SetAsync(December, [(food, 0.8m), (old, 0.2m)], Ct);
        await db.Categories.Where(c => c.Id == old).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow), Ct);

        await allocations.SetAsync(December, [(food, 0.8m), (old, 0.2m)], Ct);                     // December's own
        await Assert.ThrowsAsync<ConflictException>(() => allocations.SetAsync(December, [(food, 0.7m), (old, 0.3m)], Ct)); // November's isn't December's
    }

    [Theory]
    [InlineData("none")]
    [InlineData("out of range")]
    [InlineData("too precise")]
    [InlineData("twice")]
    public async Task Shares_that_break_the_rules_are_refused_at_shares(string kind)
    {
        await using var db = await FreshAsync();
        var food = await CategoryAsync(db, "Comida", 0);
        (Guid, decimal)[] shares = kind switch
        {
            "none" => [],
            "out of range" => [(food, 1.5m)],
            "too precise" => [(food, 0.12345m)],
            _ => [(food, 0.5m), (food, 0.5m)],
        };

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Service(db).SetAsync(December, shares, Ct));

        Assert.Equal("shares", refusal.Field);
        Assert.False(await db.BudgetAllocations.AnyAsync(Ct));
    }

    [Theory]
    [InlineData(1999, 12)]
    [InlineData(2028, 1)] // more than a year from today
    public async Task Only_months_from_2000_to_a_year_ahead_can_be_set(int year, int month)
    {
        await using var db = await FreshAsync();
        var food = await CategoryAsync(db, "Comida", 0);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Service(db).SetAsync(new(year, month, 1), [(food, 1m)], Ct));

        Assert.Equal("month", refusal.Field);
    }

    [Fact]
    public async Task A_month_is_passed_as_its_first_day()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Service(db).MonthAsync(new(2026, 12, 15), Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Service(db).SetAsync(new(2026, 12, 15), [(Guid.CreateVersion7(), 1m)], Ct));
    }

    [Fact]
    public async Task A_category_that_isnt_there_is_a_conflict_and_nothing_is_saved()
    {
        await using var db = await FreshAsync();
        var food = await CategoryAsync(db, "Comida", 0);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Service(db).SetAsync(December, [(food, 0.5m), (Guid.CreateVersion7(), 0.5m)], Ct));

        Assert.Equal(("A category listed isn't there any more.", "shares"), (refusal.Message, refusal.Field));
        Assert.False(await db.BudgetAllocations.AnyAsync(Ct));
    }

    [Fact]
    public async Task Two_saves_of_one_month_take_turns_so_one_of_them_stays_whole()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var setup = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (food, home) = (await CategoryAsync(setup, "Comida", 0), await CategoryAsync(setup, "Hogar", 1));

        // Another save holds December's lock and has written its shares, not yet committed.
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({0x416C_6C6F}, {(2026 * 12) + 12})", Ct);
        other.BudgetAllocations.AddRange(new BudgetAllocation { Month = December, CategoryId = food, Share = 0.5m }, new BudgetAllocation { Month = December, CategoryId = home, Share = 0.5m });
        await other.SaveChangesAsync(Ct);

        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var save = Service(db).SetAsync(December, [(food, 1m)], Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "pg_advisory_xact_lock", Ct);
        await otherTransaction.CommitAsync(Ct);
        await save;

        var saved = await setup.BudgetAllocations.AsNoTracking().Where(a => a.Month == December).ToListAsync(Ct);
        Assert.Equal([(food, 1m)], saved.Select(a => (a.CategoryId, a.Share)));
    }

    [Fact]
    public async Task A_save_waits_for_a_category_being_archived_and_then_sees_it_archived()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var setup = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (food, health) = (await CategoryAsync(setup, "Comida", 0), await CategoryAsync(setup, "Salud", 1));

        // Another admin is archiving Salud, not yet committed.
        await using var archiving = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archiveTransaction = await archiving.Database.BeginTransactionAsync(Ct);
        await archiving.Categories.Where(c => c.Id == health).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow), Ct);

        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var save = Service(db).SetAsync(December, [(food, 0.9m), (health, 0.1m)], Ct); // a new share for Salud
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR SHARE", Ct);
        await archiveTransaction.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => save);
        Assert.False(await setup.BudgetAllocations.AnyAsync(Ct));
    }

    [Fact]
    public async Task Shares_are_required()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => Service(db).SetAsync(December, null!, Ct));
    }

    private Allocations Service(BudgetDbContext db) => new(db, _time);

    private static async Task<Guid> CategoryAsync(BudgetDbContext db, string name, int order, bool archived = false)
    {
        var category = new Category { Name = name, SortOrder = order, ArchivedAt = archived ? DateTimeOffset.UtcNow : null };
        db.Categories.Add(category);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return category.Id;
    }

    private static async Task IncomeAsync(BudgetDbContext db, DateOnly received, decimal amount)
    {
        var member = await db.Members.Select(m => (Guid?)m.Id).FirstOrDefaultAsync(Ct) ?? await MemberAsync(db);
        db.IncomeEntries.Add(new IncomeEntry { Id = Guid.CreateVersion7(), CreatedBy = member, Kind = IncomeKind.Salary, ReceivedOn = received, Amount = amount });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private static async Task<Guid> MemberAsync(BudgetDbContext db)
    {
        var member = new Member { DisplayName = "Ana" };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        return member.Id;
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
