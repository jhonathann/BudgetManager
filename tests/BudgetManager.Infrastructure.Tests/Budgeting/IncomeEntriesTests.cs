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
        await income.AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, null), ana, Ct);
        await income.AddAsync(new(luis, IncomeKind.Salary, new(2026, 12, 1), 3_900_000m, null), luis, Ct);
        await income.AddAsync(new(null, IncomeKind.Other, new(2026, 12, 31), 120_000.5m, "Intereses"), ana, Ct);
        await income.AddAsync(new(ana, IncomeKind.Bonus, new(2026, 11, 30), 850_000m, null), ana, Ct);   // November
        await income.AddAsync(new(ana, IncomeKind.Salary, new(2027, 1, 1), 4_500_000m, null), ana, Ct);  // January

        var december = await income.MonthAsync(2026, 12, Ct);

        Assert.Equal("2026-12", december.Month);
        Assert.Equal(8_520_000.5m, december.Total);
        Assert.Equal([new DateOnly(2026, 12, 1), new(2026, 12, 15), new(2026, 12, 31)], december.Entries.Select(e => e.ReceivedOn));
        Assert.Equal((null, IncomeKind.Other, "Intereses", ana, Now), (december.Entries[2].MemberId, december.Entries[2].Kind, december.Entries[2].Description, december.Entries[2].CreatedBy, december.Entries[2].CreatedAt));
        Assert.Equal((0m, 0), ((await income.MonthAsync(2026, 10, Ct)).Total, (await income.MonthAsync(2026, 10, Ct)).Entries.Count));
    }

    [Fact]
    public async Task An_added_entry_is_answered_as_saved()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");

        var added = await Income(db).AddAsync(new(ana, IncomeKind.Bonus, new(2026, 12, 20), 850_000m, "  Prima  "), ana, Ct);

        var saved = await db.IncomeEntries.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((saved.Id, ana, IncomeKind.Bonus, new DateOnly(2026, 12, 20), 850_000m, "Prima"), (added.Id, added.MemberId, added.Kind, added.ReceivedOn, added.Amount, added.Description));
        Assert.Equal("Prima", saved.Description);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData("0", "An income is more than 0.")]
    [InlineData("-50000", "An income is more than 0.")]
    [InlineData("1000.555", "An amount has at most 2 decimals and 12 digits before them.")]
    public async Task An_amount_that_breaks_the_rules_is_refused_at_its_field(string amount, string message)
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 1), value, null), ana, Ct));

        Assert.Equal(("amount", message), (refusal.Field, refusal.Message));
        Assert.False(await db.IncomeEntries.AnyAsync(Ct));
    }

    [Fact]
    public async Task A_note_that_is_too_long_is_refused_at_its_field()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(
            () => Income(db).AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 1), 100m, new string('a', Notes.MaxLength + 1)), ana, Ct));

        Assert.Equal("description", refusal.Field);
    }

    [Fact]
    public async Task Income_is_earned_by_an_active_member_or_the_household()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var former = await MemberAsync(db, "Ex", deactivated: true);

        var deactivated = await Assert.ThrowsAsync<ConflictException>(() => Income(db).AddAsync(new(former, IncomeKind.Salary, new(2026, 12, 1), 100m, null), ana, Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => Income(db).AddAsync(new(Guid.CreateVersion7(), IncomeKind.Salary, new(2026, 12, 1), 100m, null), ana, Ct));
        await Income(db).AddAsync(new(null, IncomeKind.Other, new(2026, 12, 1), 100m, null), ana, Ct);

        Assert.Equal(("Choose an active member, or the household.", "memberId"), (deactivated.Message, deactivated.Field));
        Assert.Equal("memberId", unknown.Field);
    }

    [Fact]
    public async Task Editing_replaces_every_value()
    {
        await using var db = await FreshAsync();
        var (ana, luis) = (await MemberAsync(db, "Ana"), await MemberAsync(db, "Luis"));
        var added = await Income(db).AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, "Nómina"), ana, Ct);

        await Income(db).UpdateAsync(added.Id, new(luis, IncomeKind.Bonus, new(2026, 11, 30), 850_000.25m, null), Ct);

        var saved = await db.IncomeEntries.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((luis, IncomeKind.Bonus, new DateOnly(2026, 11, 30), 850_000.25m, (string?)null, ana), (saved.MemberId, saved.Kind, saved.ReceivedOn, saved.Amount, saved.Description, saved.CreatedBy));
    }

    [Fact]
    public async Task An_entry_may_keep_naming_a_member_deactivated_since_but_not_get_one()
    {
        await using var db = await FreshAsync();
        var (ana, luis) = (await MemberAsync(db, "Ana"), await MemberAsync(db, "Luis"));
        var theirs = await Income(db).AddAsync(new(luis, IncomeKind.Salary, new(2026, 12, 15), 3_900_000m, null), ana, Ct);
        var household = await Income(db).AddAsync(new(null, IncomeKind.Other, new(2026, 12, 15), 100m, null), ana, Ct);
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
        var added = await Income(db).AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct);

        await Assert.ThrowsAsync<InvalidValueException>(() => Income(db).UpdateAsync(added.Id, new(ana, IncomeKind.Salary, new(2026, 12, 15), 0m, null), Ct));
        var unknown = await Assert.ThrowsAsync<NotFoundException>(() => Income(db).UpdateAsync(Guid.CreateVersion7(), new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), Ct));

        Assert.Equal("No such income entry.", unknown.Message);
    }

    [Fact]
    public async Task An_entry_deleted_while_it_is_edited_is_gone()
    {
        // The edit read the entry, then it was deleted before the change was written.
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var ana = await MemberAsync(db, "Ana");
        var added = await Income(db).AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct);
        var options = new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database))
            .AddInterceptors(new DeleteBeforeUpdate(database, added.Id));
        await using var editing = new BudgetDbContext(options.Options);

        await Assert.ThrowsAsync<NotFoundException>(() => Income(editing).UpdateAsync(added.Id, new(ana, IncomeKind.Salary, new(2026, 12, 15), 200m, null), Ct));
    }

    [Fact]
    public async Task Deleting_removes_an_entry_for_good()
    {
        await using var db = await FreshAsync();
        var ana = await MemberAsync(db, "Ana");
        var added = await Income(db).AddAsync(new(ana, IncomeKind.Salary, new(2026, 12, 15), 100m, null), ana, Ct);

        await Income(db).DeleteAsync(added.Id, Ct);
        var again = await Assert.ThrowsAsync<NotFoundException>(() => Income(db).DeleteAsync(added.Id, Ct));

        Assert.False(await db.IncomeEntries.AnyAsync(Ct));
        Assert.Equal("No such income entry.", again.Message);
    }

    [Fact]
    public async Task Values_are_required()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => Income(db).AddAsync(null!, Guid.CreateVersion7(), Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Income(db).UpdateAsync(Guid.CreateVersion7(), null!, Ct));
    }

    private IncomeEntries Income(BudgetDbContext db) => new(db, _time);

    private static async Task<Guid> MemberAsync(BudgetDbContext db, string name, bool deactivated = false)
    {
        var member = new Member { DisplayName = name, DeactivatedAt = deactivated ? Now : null };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        db.Entry(member).State = EntityState.Detached;
        return member.Id;
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));

    /// <summary>Deletes the entry (on another connection) just before the edit's UPDATE runs.</summary>
    private sealed class DeleteBeforeUpdate(string database, Guid entry) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE income_entries", StringComparison.Ordinal))
            {
                await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
                await other.IncomeEntries.Where(i => i.Id == entry).ExecuteDeleteAsync(cancellationToken);
            }

            return result;
        }
    }
}
