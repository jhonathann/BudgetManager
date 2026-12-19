using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Budgeting;

/// <summary>Income entries (D14, #22), each test on a fresh database. All names and amounts are made up (D12).</summary>
public class IncomeEntriesTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task A_month_lists_what_was_received_in_it_in_order_with_its_total()
    {
        await using var db = await FreshAsync();
        var (ana, luis) = (await MemberAsync(db, "Ana"), await MemberAsync(db, "Luis"));
        var income = Income(db);
        await income.AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, null), ana, Ct);
        await income.AddAsync(Guid.CreateVersion7(), new(luis, IncomeKind.Salary, new(2026, 12, 1), 3_900_000m, null), luis, Ct);
        await income.AddAsync(Guid.CreateVersion7(), new(null, IncomeKind.Other, new(2026, 12, 31), 120_000.5m, "Intereses"), ana, Ct);
        await income.AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Bonus, new(2026, 11, 30), 850_000m, null), ana, Ct);   // November
        await income.AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2027, 1, 1), 4_500_000m, null), ana, Ct);  // January

        var december = await income.MonthAsync(new DateOnly(2026, 12, 1), Ct);

        Assert.Equal(new DateOnly(2026, 12, 1), december.Month);
        Assert.Equal(8_520_000.5m, december.Total);
        Assert.Equal([new DateOnly(2026, 12, 1), new(2026, 12, 15), new(2026, 12, 31)], december.Entries.Select(e => e.ReceivedOn));
        Assert.Equal((null, IncomeKind.Other, "Intereses", ana, Now), (december.Entries[2].MemberId, december.Entries[2].Kind, december.Entries[2].Description, december.Entries[2].CreatedBy, december.Entries[2].CreatedAt));
        Assert.Equal((0m, 0), ((await income.MonthAsync(new DateOnly(2026, 10, 1), Ct)).Total, (await income.MonthAsync(new DateOnly(2026, 10, 1), Ct)).Entries.Count));
    }

    [Fact]
    public async Task An_added_entry_is_answered_as_saved()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");

        var (added, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Bonus, new(2026, 12, 20), 850_000m, "  Prima  "), ana, Ct);

        var saved = await db.IncomeEntries.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((saved.Id, ana, IncomeKind.Bonus, new DateOnly(2026, 12, 20), 850_000m, "Prima"), (added.Id, added.MemberId, added.Kind, added.ReceivedOn, added.Amount, added.Description));
        Assert.Equal("Prima", saved.Description);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData("0", "An income is more than 0.")]
    [InlineData("1000.555", "An amount has at most 2 decimals and 12 digits before them.")]
    public async Task An_amount_that_breaks_the_rules_is_refused_at_its_field(string amount, string message)
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 1), value, null), ana, Ct));

        Assert.Equal(("amount", message), (refusal.Field, refusal.Message));
        Assert.False(await db.IncomeEntries.AnyAsync(Ct));
    }

    [Theory]
    [InlineData("2062-12-15")] // a typo for 2026
    [InlineData("1999-12-31")]
    public async Task A_date_outside_2000_to_a_year_ahead_is_refused_at_its_field(string received)
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var date = DateOnly.Parse(received, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, date, 100m, null), ana, Ct));
        var (entry, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct);
        var edit = await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).UpdateAsync(entry.Id, new(ana, IncomeKind.Salary, date, 100m, null), Ct));

        Assert.Equal(("receivedOn", "receivedOn"), (refusal.Field, edit.Field));
    }

    [Fact]
    public async Task Sending_a_new_entry_again_saves_nothing_new()
    {
        // A retry after the first answer was lost: same id, same values.
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var id = Guid.CreateVersion7();
        var values = new IncomeEntryValues(ana, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, "  Nómina ");

        var first = await Income(db).AddAsync(id, values, ana, Ct);
        _time.Advance(TimeSpan.FromMinutes(1));
        var again = await Income(db).AddAsync(id, values, ana, Ct);

        Assert.Equal((true, false), (first.Created, again.Created));
        Assert.Equal(first.Entry, again.Entry); // the entry saved the first time
        Assert.Equal(4_500_000m, (await Income(db).MonthAsync(new DateOnly(2026, 12, 1), Ct)).Total);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task An_id_taken_by_different_values_is_refused()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var id = Guid.CreateVersion7();
        await Income(db).AddAsync(id, new(ana, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, null), ana, Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Income(db).AddAsync(id, new(ana, IncomeKind.Salary, new(2026, 12, 15), 4_000_000m, null), ana, Ct));

        Assert.Equal(("An entry with this id is already saved, with other values.", "id"), (refusal.Message, refusal.Field)); // the app can tell it's saved
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_retry_whose_entry_is_deleted_meanwhile_is_asked_to_try_again()
    {
        // The entry is deleted between the clash on its id and reading it back.
        var database = await postgres.CreateDatabaseAsync();
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var ana = await MemberAsync(other, "Ana");
        var id = Guid.CreateVersion7();
        var values = new IncomeEntryValues(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null);
        await Income(other).AddAsync(id, values, ana, Ct);
        var deleteOnClash = new DeleteOnClash(() => Income(other).DeleteAsync(id, Ct));
        await using var db = new BudgetDbContext(new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database)).AddInterceptors(deleteOnClash).Options);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Income(db).AddAsync(id, values, ana, Ct));

        Assert.Equal(("The entry was deleted while this one was being saved; try again.", (string?)null), (refusal.Message, refusal.Field));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Any_other_failure_to_save_passes_through_and_leaves_nothing_tracked()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var setup = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var ana = await MemberAsync(setup, "Ana");
        var options = new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database)).AddInterceptors(new FailSaves());
        await using var db = new BudgetDbContext(options.Options);

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct));

        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_new_entrys_id_is_a_uuid_v7()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).AddAsync(Guid.NewGuid(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct));

        Assert.Equal("id", refusal.Field);
    }

    [Fact]
    public async Task A_note_that_is_too_long_is_refused_at_its_field()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(
            () => Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 1), 100m, new string('a', Notes.MaxLength + 1)), ana, Ct));

        Assert.Equal("description", refusal.Field);
    }

    [Fact]
    public async Task Income_is_earned_by_an_active_member_or_the_household()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var former = await MemberAsync(db, "Ex", deactivated: true);

        var deactivated = await Assert.ThrowsAsync<ConflictException>(() => Income(db).AddAsync(Guid.CreateVersion7(), new(former, IncomeKind.Salary, new(2026, 12, 1), 100m, null), ana, Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => Income(db).AddAsync(Guid.CreateVersion7(), new(Guid.CreateVersion7(), IncomeKind.Salary, new(2026, 12, 1), 100m, null), ana, Ct));
        await Income(db).AddAsync(Guid.CreateVersion7(), new(null, IncomeKind.Other, new(2026, 12, 1), 100m, null), ana, Ct);

        Assert.Equal(("Choose an active member, or the household.", "memberId"), (deactivated.Message, deactivated.Field));
        Assert.Equal("memberId", unknown.Field);
    }

    [Fact]
    public async Task Editing_replaces_every_value()
    {
        await using var db = await FreshAsync();
        var (ana, luis) = (await MemberAsync(db, "Ana"), await MemberAsync(db, "Luis"));
        var (added, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, "Nómina"), ana, Ct);

        await Income(db).UpdateAsync(added.Id, new(luis, IncomeKind.Bonus, new(2026, 11, 30), 850_000.25m, null), Ct);

        var saved = await db.IncomeEntries.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((luis, IncomeKind.Bonus, new DateOnly(2026, 11, 30), 850_000.25m, (string?)null, ana), (saved.MemberId, saved.Kind, saved.ReceivedOn, saved.Amount, saved.Description, saved.CreatedBy));
    }

    [Fact]
    public async Task An_entry_may_keep_naming_a_member_deactivated_since_but_not_get_one()
    {
        await using var db = await FreshAsync();
        var (ana, luis) = (await MemberAsync(db, "Ana"), await MemberAsync(db, "Luis"));
        var (theirs, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(luis, IncomeKind.Salary, new(2026, 12, 15), 3_900_000m, null), ana, Ct);
        var (household, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(null, IncomeKind.Other, new(2026, 12, 15), 100m, null), ana, Ct);
        await db.Members.Where(m => m.Id == luis).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Now), Ct);

        await Income(db).UpdateAsync(theirs.Id, new(luis, IncomeKind.Salary, new(2026, 12, 15), 4_000_000m, "Corregido"), Ct);
        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Income(db).UpdateAsync(household.Id, new(luis, IncomeKind.Other, new(2026, 12, 15), 100m, null), Ct));

        Assert.Equal(4_000_000m, (await db.IncomeEntries.AsNoTracking().SingleAsync(i => i.Id == theirs.Id, Ct)).Amount);
        Assert.Equal("memberId", refusal.Field);
    }

    [Fact]
    public async Task Editing_checks_its_values_and_that_the_entry_is_there()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var (added, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct);

        await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).UpdateAsync(added.Id, new(ana, IncomeKind.Salary, new(2026, 12, 15), 0m, null), Ct));
        var unknown = await Assert.ThrowsAsync<NotFoundException>(() => Income(db).UpdateAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), Ct));

        Assert.Equal("No such income entry.", unknown.Message);
    }

    [Fact]
    public async Task Deleting_removes_an_entry_for_good()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var (added, _) = await Income(db).AddAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct);

        await Income(db).DeleteAsync(added.Id, Ct);
        var again = await Assert.ThrowsAsync<NotFoundException>(() => Income(db).DeleteAsync(added.Id, Ct));

        Assert.False(await db.IncomeEntries.AnyAsync(Ct));
        Assert.Equal("No such income entry.", again.Message);
    }

    [Fact]
    public async Task A_month_is_passed_as_its_first_day()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Income(db).MonthAsync(new DateOnly(2026, 12, 15), Ct));
    }

    [Fact]
    public async Task Values_are_required()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => Income(db).AddAsync(Guid.CreateVersion7(), null!, Guid.CreateVersion7(), Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Income(db).UpdateAsync(Guid.CreateVersion7(), null!, Ct));
    }

    private IncomeEntries Income(BudgetDbContext db) => new(db, _time);

    /// <summary>Makes every save fail for a reason that isn't a reused id.</summary>
    private sealed class FailSaves : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Simulated failure.", new InvalidOperationException("Not a reused id."));
    }

    /// <summary>Runs <paramref name="delete"/> when a save fails, as if another phone deleted the entry just then.</summary>
    private sealed class DeleteOnClash(Func<Task> delete) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override async Task SaveChangesFailedAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextErrorEventData eventData, CancellationToken cancellationToken = default) =>
            await delete();
    }

    private static async Task<Guid> MemberAsync(BudgetDbContext db, string name, bool deactivated = false)
    {
        var member = new Member { DisplayName = name, DeactivatedAt = deactivated ? Now : null };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        db.Entry(member).State = EntityState.Detached;
        return member.Id;
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
