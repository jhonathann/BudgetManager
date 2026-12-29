using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Wealth;

/// <summary>The accounts' records (D35, #178), each test on a fresh database. Names and amounts are made up (D12).</summary>
public class AccountEntriesTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 28);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    // ---- One record

    [Fact]
    public async Task A_record_is_added_under_the_app_s_id_and_a_retry_saves_nothing_new()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var id = Guid.CreateVersion7();

        var (added, created) = await Entries(db).AddAsync(id, fund, new(new(2026, 12, 1), 1_000m, 500m), ana, Ct);
        var (again, createdAgain) = await Entries(db).AddAsync(id, fund, new(new(2026, 12, 1), 1_000m, 500m), ana, Ct);

        Assert.Equal((id, new DateOnly(2026, 12, 1), 1_000m, 500m, 1_500m, ana, true), (added.Id, added.RecordedOn, added.ValueBefore, added.Contribution, added.ValueAfter, added.CreatedBy, created));
        Assert.Equal((added, false), (again, createdAgain));
        Assert.Equal(1, await db.AccountEntries.CountAsync(Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_retry_with_other_values_is_refused_at_the_id_and_one_after_an_archive_answers_with_the_record()
    {
        await using var db = await FreshAsync();
        var (ana, cash) = await SetUpAsync(db, followed: false);
        var id = Guid.CreateVersion7();
        await Entries(db).AddAsync(id, cash, new(new(2026, 12, 1), 0m, 0m), ana, Ct);

        var other = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).AddAsync(id, cash, new(new(2026, 12, 1), 5m, 0m), ana, Ct));
        await Accounts(db).ArchiveAsync(cash, Ct); // its latest value is 0
        var (_, created) = await Entries(db).AddAsync(id, cash, new(new(2026, 12, 1), 0m, 0m), ana, Ct);

        Assert.Equal(("A record with this id is already saved, with other values.", "id"), (other.Message, other.Field));
        Assert.False(created);
    }

    [Fact]
    public async Task A_new_record_s_id_is_one_the_app_made()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).AddAsync(Guid.NewGuid(), fund, new(Today, 1m, 0m), ana, Ct));

        Assert.Equal("id", refusal.Field);
    }

    [Theory]
    [InlineData(1999, 12, 31)]
    [InlineData(2026, 12, 29)] // tomorrow
    public async Task A_record_s_date_is_from_2000_to_today(int year, int month, int day)
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(year, month, day), 1m, 0m), ana, Ct));
        await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(2000, 1, 1), 1m, 0m), ana, Ct);
        await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 1m, 0m), ana, Ct);

        Assert.Equal(("recordedOn", "A date from 2000-01-01 to today (2026-12-28)."), (refusal.Field, refusal.Message));
    }

    [Fact]
    public async Task Today_is_the_family_s_date_so_an_evening_can_t_note_tomorrow()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        _time.SetUtcNow(new DateTimeOffset(2026, 12, 29, 1, 0, 0, TimeSpan.Zero)); // 28 December, 8 p.m. in Bogotá

        var tomorrow = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(2026, 12, 29), 1m, 0m), ana, Ct));
        var day = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).SaveDayAsync(new(2026, 12, 29), [new(fund, 1m, 0m)], ana, Ct));
        await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(2026, 12, 28), 1m, 0m), ana, Ct);

        Assert.Equal(("recordedOn", "recordedOn"), (tomorrow.Field, day.Field));
    }

    [Fact]
    public async Task An_account_no_longer_followed_keeps_its_contributions_but_gets_no_new_ones()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var (entry, _) = await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(2026, 12, 1), 1_000m, 500m), ana, Ct);
        await db.Accounts.Where(a => a.Id == fund).ExecuteUpdateAsync(set => set.SetProperty(a => a.FollowsReturn, false), Ct);

        await Entries(db).UpdateAsync(entry.Id, new(new(2026, 12, 1), 1_010m, 500m), Ct); // the value fixed, its contribution kept
        await Entries(db).SaveDayAsync(new(2026, 12, 1), [new(fund, 1_020m, 500m)], ana, Ct); // the same, from «Actualizar saldos»
        var changed = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).UpdateAsync(entry.Id, new(new(2026, 12, 1), 1_020m, 400m), Ct));
        var added = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).SaveDayAsync(Today, [new(fund, 1_600m, 100m)], ana, Ct));

        Assert.Equal(("contribution", "accounts[0].contribution"), (changed.Field, added.Field));
        var saved = await db.AccountEntries.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((1_020m, 500m), (saved.ValueBefore, saved.Contribution));
    }

    [Theory]
    [InlineData(true, "-1", "0", "valueBefore")]
    [InlineData(true, "100", "-100.01", "contribution")]  // more taken out than there was
    [InlineData(true, "100", "0.001", "contribution")]
    [InlineData(false, "100", "50", "contribution")]      // not followed: no contributions
    public async Task A_record_breaking_a_rule_is_refused_at_its_field(bool followed, string valueBefore, string contribution, string field)
    {
        await using var db = await FreshAsync();
        var (ana, account) = await SetUpAsync(db, followed);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), account, new(Today, Amount(valueBefore), Amount(contribution)), ana, Ct));

        Assert.Equal(field, refusal.Field);
        Assert.False(await db.AccountEntries.AnyAsync(Ct));
    }

    [Fact]
    public async Task An_account_has_at_most_one_record_a_day()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 1m, 0m), ana, Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 2m, 0m), ana, Ct));

        Assert.Equal(("This account already has a record on that day.", "recordedOn"), (refusal.Message, refusal.Field));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Only_an_active_account_takes_a_record()
    {
        await using var db = await FreshAsync();
        var (ana, cash) = await SetUpAsync(db, followed: false);
        await Accounts(db).ArchiveAsync(cash, Ct);

        var archived = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), cash, new(Today, 1m, 0m), ana, Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), new(Today, 1m, 0m), ana, Ct));

        Assert.All(new[] { archived, unknown }, c => Assert.Equal(("Choose an active account.", "accountId"), (c.Message, c.Field)));
    }

    [Fact]
    public async Task A_save_racing_another_with_the_same_id_answers_with_that_one()
    {
        // Two sends of one record at once: the other saves just before this one, which clashes on the id. (One deleted
        // meanwhile can't happen: a delete holds the account alone, so it waits for this save.)
        var database = await postgres.CreateDatabaseAsync();
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fund) = await SetUpAsync(other, followed: true);
        var id = Guid.CreateVersion7();
        var values = new AccountEntryValues(Today, 1_000m, 0m);
        var race = new RaceOnSave(() => Entries(other).AddAsync(id, fund, values, ana, Ct));
        await using var db = new BudgetDbContext(new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database)).AddInterceptors(race).Options);

        Assert.False((await Entries(db).AddAsync(id, fund, values, ana, Ct)).Created);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_save_that_fails_for_another_reason_is_not_taken_for_a_retry()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var setup = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fund) = await SetUpAsync(setup, followed: true);
        await using var db = new BudgetDbContext(new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database)).AddInterceptors(new FailSaves()).Options);

        await Assert.ThrowsAsync<DbUpdateException>(() => Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 1m, 0m), ana, Ct));

        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_record_s_date_and_values_are_edited_with_the_same_rules()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var (first, _) = await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(2026, 11, 1), 1_000m, 0m), ana, Ct);
        await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(new(2026, 12, 1), 1_100m, 0m), ana, Ct);

        await Entries(db).UpdateAsync(first.Id, new(new(2026, 10, 1), 900m, 100m), Ct);
        var taken = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).UpdateAsync(first.Id, new(new(2026, 12, 1), 900m, 0m), Ct));
        var rule = await Assert.ThrowsAsync<InvalidValueException>(() => Entries(db).UpdateAsync(first.Id, new(new(2026, 10, 1), 900m, -901m), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => Entries(db).UpdateAsync(Guid.CreateVersion7(), new(Today, 1m, 0m), Ct));

        Assert.Equal(("recordedOn", "contribution"), (taken.Field, rule.Field));
        var saved = await db.AccountEntries.AsNoTracking().SingleAsync(e => e.Id == first.Id, Ct);
        Assert.Equal((new DateOnly(2026, 10, 1), 900m, 100m, ana), (saved.RecordedOn, saved.ValueBefore, saved.Contribution, saved.CreatedBy));
    }

    [Fact]
    public async Task A_record_is_deleted_for_good()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var (entry, _) = await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 1m, 0m), ana, Ct);

        await Entries(db).DeleteAsync(entry.Id, Ct);

        Assert.False(await db.AccountEntries.AnyAsync(Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => Entries(db).DeleteAsync(entry.Id, Ct));
    }

    [Fact]
    public async Task An_archived_account_s_records_are_neither_edited_nor_deleted()
    {
        await using var db = await FreshAsync();
        var (ana, cash) = await SetUpAsync(db, followed: false);
        var (entry, _) = await Entries(db).AddAsync(Guid.CreateVersion7(), cash, new(Today, 0m, 0m), ana, Ct);
        await Accounts(db).ArchiveAsync(cash, Ct);

        var edit = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).UpdateAsync(entry.Id, new(Today, 5m, 0m), Ct));
        var delete = await Assert.ThrowsAsync<ConflictException>(() => Entries(db).DeleteAsync(entry.Id, Ct));

        Assert.All(new[] { edit, delete }, c => Assert.Equal(("That account is archived: restore it first.", (string?)null), (c.Message, c.Field)));
        Assert.Equal(0m, (await db.AccountEntries.AsNoTracking().SingleAsync(Ct)).ValueBefore);
    }

    // ---- A day's records

    [Fact]
    public async Task A_day_s_records_are_added_or_replaced_all_at_once()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var beto = await TestData.SavedMemberAsync(db, Ct, "Beto");
        var cash = await TestData.SavedAccountAsync(db, "Efectivo", AccountKind.Cash, Ct);
        await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 1_000m, 0m), ana, Ct); // noted before, by Ana

        await Entries(db).SaveDayAsync(Today, [new(cash, 50_000m, 0m), new(fund, 1_020m, 300m)], beto, Ct);

        var day = await db.AccountEntries.AsNoTracking().Where(e => e.RecordedOn == Today).OrderBy(e => e.ValueBefore).ToListAsync(Ct);
        Assert.Equal([(fund, 1_020m, 300m, ana), (cash, 50_000m, 0m, beto)], day.Select(e => (e.AccountId, e.ValueBefore, e.Contribution, e.CreatedBy)));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_day_s_save_breaking_a_rule_saves_nothing_and_names_the_account()
    {
        await using var db = await FreshAsync();
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var cash = await TestData.SavedAccountAsync(db, "Efectivo", AccountKind.Cash, Ct);
        var closed = await TestData.SavedAccountAsync(db, "Cerrada", AccountKind.Bank, Ct, archived: true);
        var closedLater = await TestData.SavedAccountAsync(db, "Otra cerrada", AccountKind.Bank, Ct, archived: true); // a later id
        var entries = Entries(db);

        var date = await Assert.ThrowsAsync<InvalidValueException>(() => entries.SaveDayAsync(Today.AddDays(1), [new(fund, 1m, 0m)], ana, Ct));
        var none = await Assert.ThrowsAsync<InvalidValueException>(() => entries.SaveDayAsync(Today, [], ana, Ct));
        var twice = await Assert.ThrowsAsync<InvalidValueException>(() => entries.SaveDayAsync(Today, [new(fund, 1m, 0m), new(cash, 1m, 0m), new(fund, 2m, 0m)], ana, Ct));
        var value = await Assert.ThrowsAsync<InvalidValueException>(() => entries.SaveDayAsync(Today, [new(fund, 1m, 0m), new(cash, -1m, 0m)], ana, Ct));
        var contribution = await Assert.ThrowsAsync<InvalidValueException>(() => entries.SaveDayAsync(Today, [new(fund, 1m, 0m), new(cash, 1m, 5m)], ana, Ct));
        var archived = await Assert.ThrowsAsync<ConflictException>(() => entries.SaveDayAsync(Today, [new(fund, 1m, 0m), new(closed, 1m, 0m)], ana, Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => entries.SaveDayAsync(Today, [new(Guid.CreateVersion7(), 1m, 0m)], ana, Ct));
        var reversed = await Assert.ThrowsAsync<ConflictException>(() => entries.SaveDayAsync(Today, [new(fund, 1m, 0m), new(closedLater, 1m, 0m), new(closed, 1m, 0m)], ana, Ct)); // the first as sent, not by id

        Assert.Equal(
            ["recordedOn", "accounts", "accounts[2].accountId", "accounts[1].valueBefore", "accounts[1].contribution", "accounts[1].accountId", "accounts[0].accountId", "accounts[1].accountId"],
            new[] { date.Field, none.Field, twice.Field, value.Field, contribution.Field, archived.Field, unknown.Field, reversed.Field });
        Assert.False(await db.AccountEntries.AnyAsync(Ct)); // the fund's value wasn't saved either
    }

    // ---- At the same moment

    [Fact]
    public async Task A_record_waits_for_its_account_being_archived_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, cash) = await SetUpAsync(db, followed: false);

        await using var archivingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archiving = await archivingDb.Database.BeginTransactionAsync(Ct);
        await archivingDb.Database.ExecuteSqlAsync($"SELECT 1 FROM accounts WHERE id = {cash} FOR UPDATE", Ct);
        await archivingDb.Database.ExecuteSqlAsync($"UPDATE accounts SET archived_at = now() WHERE id = {cash}", Ct);

        await using var notingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var note = Entries(notingDb).AddAsync(Guid.CreateVersion7(), cash, new(Today, 500m, 0m), ana, Ct);
        await WaitUntilBlockedThenCommitAsync(database, "FOR SHARE", archiving);

        Assert.Equal("accountId", (await Assert.ThrowsAsync<ConflictException>(() => note)).Field);
        Assert.False(await db.AccountEntries.AnyAsync(Ct)); // no value left in an archived account
    }

    [Fact]
    public async Task A_record_waits_for_a_day_being_saved_on_its_account()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fund) = await SetUpAsync(db, followed: true);

        // A day's save in progress: it holds the account and has noted its value.
        await using var savingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var saving = await savingDb.Database.BeginTransactionAsync(Ct);
        await savingDb.Database.ExecuteSqlAsync($"SELECT 1 FROM accounts WHERE id = {fund} FOR NO KEY UPDATE", Ct);
        await savingDb.Database.ExecuteSqlAsync(
            $"INSERT INTO account_entries (id, account_id, recorded_on, value_before, contribution, created_by) VALUES ({Guid.CreateVersion7()}, {fund}, {Today}, 1000, 0, {ana})", Ct);

        await using var notingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var note = Entries(notingDb).AddAsync(Guid.CreateVersion7(), fund, new(Today, 2_000m, 0m), ana, Ct);
        await WaitUntilBlockedThenCommitAsync(database, "FOR SHARE", saving);

        Assert.Equal("recordedOn", (await Assert.ThrowsAsync<ConflictException>(() => note)).Field); // the day's value is there now
    }

    [Fact]
    public async Task A_day_s_save_waits_for_a_record_being_noted_on_its_account_and_replaces_it()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fund) = await SetUpAsync(db, followed: true);

        // A record being noted: it holds the account (as AddAsync does) and has inserted its row.
        await using var notingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var noting = await notingDb.Database.BeginTransactionAsync(Ct);
        await notingDb.Database.ExecuteSqlAsync($"SELECT 1 FROM accounts WHERE id = {fund} FOR SHARE", Ct);
        await notingDb.Database.ExecuteSqlAsync(
            $"INSERT INTO account_entries (id, account_id, recorded_on, value_before, contribution, created_by) VALUES ({Guid.CreateVersion7()}, {fund}, {Today}, 1000, 0, {ana})", Ct);

        await using var savingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var save = Entries(savingDb).SaveDayAsync(Today, [new(fund, 1_200m, 0m)], ana, Ct);
        await WaitUntilBlockedThenCommitAsync(database, "FOR NO KEY UPDATE", noting);

        await save;
        Assert.Equal(1_200m, (await db.AccountEntries.AsNoTracking().SingleAsync(Ct)).ValueBefore); // the record noted, replaced
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_edit_or_a_delete_waits_for_its_account_being_archived_and_is_refused(bool deleting)
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, cash) = await SetUpAsync(db, followed: false);
        var (entry, _) = await Entries(db).AddAsync(Guid.CreateVersion7(), cash, new(Today, 0m, 0m), ana, Ct);

        // An archive in progress: it locks the account (as ArchiveAsync does), its latest value being 0.
        await using var archivingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archiving = await archivingDb.Database.BeginTransactionAsync(Ct);
        await archivingDb.Database.ExecuteSqlAsync($"SELECT 1 FROM accounts WHERE id = {cash} FOR UPDATE", Ct);
        await archivingDb.Database.ExecuteSqlAsync($"UPDATE accounts SET archived_at = now() WHERE id = {cash}", Ct);

        await using var thisDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var change = deleting ? Entries(thisDb).DeleteAsync(entry.Id, Ct) : Entries(thisDb).UpdateAsync(entry.Id, new(Today, 500m, 0m), Ct);
        await WaitUntilBlockedThenCommitAsync(database, "FOR NO KEY UPDATE", archiving);

        Assert.Equal("That account is archived: restore it first.", (await Assert.ThrowsAsync<ConflictException>(() => change)).Message);
        Assert.Equal(0m, (await db.AccountEntries.AsNoTracking().SingleAsync(Ct)).ValueBefore); // its closing 0 stays
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_edit_or_a_delete_waiting_for_a_delete_in_progress_finds_nothing(bool deleting)
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fund) = await SetUpAsync(db, followed: true);
        var (entry, _) = await Entries(db).AddAsync(Guid.CreateVersion7(), fund, new(Today, 1m, 0m), ana, Ct);

        // Another member's delete in progress: it holds the account alone (as DeleteAsync does) and has deleted the row.
        await using var otherDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var other = await otherDb.Database.BeginTransactionAsync(Ct);
        await otherDb.Database.ExecuteSqlAsync($"SELECT 1 FROM accounts WHERE id = {fund} FOR NO KEY UPDATE", Ct);
        await otherDb.Database.ExecuteSqlAsync($"DELETE FROM account_entries WHERE id = {entry.Id}", Ct);

        await using var thisDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var change = deleting ? Entries(thisDb).DeleteAsync(entry.Id, Ct) : Entries(thisDb).UpdateAsync(entry.Id, new(Today, 2m, 0m), Ct);
        await WaitUntilBlockedThenCommitAsync(database, "FOR NO KEY UPDATE", other);

        Assert.Equal("No such record.", (await Assert.ThrowsAsync<NotFoundException>(() => change)).Message);
    }

    [Fact]
    public void Only_the_one_record_a_day_index_refusing_a_record_is_a_day_taken()
    {
        Assert.True(AccountEntries.IsDayTaken(Postgres(PostgresErrorCodes.UniqueViolation, "ix_account_entries_account_id_recorded_on")));
        Assert.False(AccountEntries.IsDayTaken(Postgres(PostgresErrorCodes.UniqueViolation, "pk_account_entries"))); // another unique index
        Assert.False(AccountEntries.IsDayTaken(Postgres(PostgresErrorCodes.CheckViolation, "ix_account_entries_account_id_recorded_on")));
        Assert.False(AccountEntries.IsDayTaken(new InvalidOperationException()));
        Assert.False(AccountEntries.IsDayTaken(null));

        static PostgresException Postgres(string sqlState, string constraint) => new("refused", "ERROR", "ERROR", sqlState, constraintName: constraint);
    }

    /// <summary>
    /// Waits until a query holding <paramref name="fragment"/> waits for a lock, then commits <paramref name="holder"/>
    /// either way, so a missing lock fails the test rather than leaving it waiting.
    /// </summary>
    private static async Task WaitUntilBlockedThenCommitAsync(string database, string fragment, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction holder)
    {
        try
        {
            await PostgresFixture.WaitUntilBlockedAsync(database, fragment, Ct);
        }
        finally
        {
            await holder.CommitAsync(Ct);
        }
    }

    private static async Task<(Guid Member, Guid Account)> SetUpAsync(BudgetDbContext db, bool followed)
    {
        var member = await TestData.SavedMemberAsync(db, Ct);
        var account = followed
            ? await TestData.SavedAccountAsync(db, "Fondo", AccountKind.Investment, Ct, institution: "Fondora", followed: true)
            : await TestData.SavedAccountAsync(db, "Caja", AccountKind.Cash, Ct);
        return (member, account);
    }

    private static decimal Amount(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private AccountEntries Entries(BudgetDbContext db) => new(db, _time);

    private WealthAccounts Accounts(BudgetDbContext db) => new(db, _time);

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
