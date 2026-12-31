using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Wealth;

/// <summary>The accounts' settings (D35, #178), each test on a fresh database. Names and amounts are made up (D12).</summary>
public class WealthAccountsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    // ---- Adding and editing

    [Fact]
    public async Task An_account_is_added_trimmed_with_nothing_noted_yet()
    {
        await using var db = await FreshAsync();
        var owner = await TestData.SavedMemberAsync(db, Ct);

        var added = await Accounts(db).AddAsync(Values("  Portafolio 1 ", AccountKind.Investment, " Fondora ", owner, followed: true, fixedAmount: 700_000m), Ct);

        Assert.Equal(("Portafolio 1", AccountKind.Investment, "Fondora", (Guid?)owner, true, (decimal?)700_000m, false, (DateOnly?)null, 0m),
            (added.Name, added.Kind, added.Institution, added.OwnerMemberId, added.FollowsReturn, added.FixedMonthlyContribution, added.Archived, added.LatestOn, added.Value));
        Assert.Equal(new ReturnsResponse(0m, 0m, 0m, null, null, null, null), added.Returns);
        var saved = await db.Accounts.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((added.Id, "Portafolio 1", "Fondora", Now), (saved.Id, saved.Name, saved.Institution, saved.CreatedAt));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task An_empty_institution_is_none(string? institution)
    {
        await using var db = await FreshAsync();

        var added = await Accounts(db).AddAsync(Values("Efectivo", AccountKind.Cash, institution), Ct);

        Assert.Null(added.Institution);
        Assert.Null((await db.Accounts.AsNoTracking().SingleAsync(Ct)).Institution);
    }

    [Fact]
    public async Task An_edit_sets_every_setting_and_clears_what_is_left_out()
    {
        await using var db = await FreshAsync();
        var owner = await TestData.SavedMemberAsync(db, Ct);
        var accounts = Accounts(db);
        var fund = await accounts.AddAsync(Values("Fondo", AccountKind.Investment, "Fondora", owner, followed: true, fixedAmount: 100m), Ct);

        await accounts.UpdateAsync(fund.Id, Values(" Ahorro ", AccountKind.Savings, null), Ct);

        var saved = await db.Accounts.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("Ahorro", AccountKind.Savings, (string?)null, (Guid?)null, false, (decimal?)null),
            (saved.Name, saved.Kind, saved.Institution, saved.OwnerMemberId, saved.FollowsReturn, saved.FixedMonthlyContribution));
    }

    [Fact]
    public async Task Names_are_unique_among_the_active_accounts_of_one_institution_ignoring_capitals()
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);
        await accounts.AddAsync(Values("Portafolio 1", AccountKind.Investment, "Fondora"), Ct);
        var other = await accounts.AddAsync(Values("Portafolio 1", AccountKind.Investment, "Banco"), Ct); // another institution
        await accounts.AddAsync(Values("Efectivo", AccountKind.Cash, null), Ct);

        var taken = await Assert.ThrowsAsync<ConflictException>(() => accounts.AddAsync(Values("PORTAFOLIO 1", AccountKind.Investment, "fondora"), Ct));
        var none = await Assert.ThrowsAsync<ConflictException>(() => accounts.AddAsync(Values("efectivo", AccountKind.Cash, null), Ct)); // no institution is one too
        var renamed = await Assert.ThrowsAsync<ConflictException>(() => accounts.UpdateAsync(other.Id, Values("portafolio 1", AccountKind.Investment, "FONDORA"), Ct));

        Assert.All(new[] { taken, none, renamed }, c => Assert.Equal("name", c.Field));
        Assert.Equal("There's already an active account named 'efectivo' without an institution.", none.Message);
        Assert.Equal(3, await db.Accounts.CountAsync(Ct));
    }

    [Theory]
    [InlineData(null, "Fondora", "name")]
    [InlineData("  ", "Fondora", "name")]
    [InlineData("Fondo", "Una institución con un nombre de más de cien caracteres, que nadie escribiría en un formulario de verdad, nunca", "institution")]
    [InlineData("Fondo\u200B", "Fondora", "name")] // a hidden character
    public async Task A_name_or_an_institution_that_breaks_the_naming_rule_is_refused(string? name, string institution, string field)
    {
        await using var db = await FreshAsync();

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Accounts(db).AddAsync(Values(name, AccountKind.Investment, institution), Ct));

        Assert.Equal(field, refusal.Field);
    }

    [Theory]
    [InlineData(AccountKind.Debt)]
    [InlineData(AccountKind.CreditCard)]
    public async Task What_is_owed_can_t_be_followed_nor_get_a_fixed_contribution(AccountKind kind)
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);
        var loan = await accounts.AddAsync(Values("Préstamo", kind, "Banco"), Ct);

        var followed = await Assert.ThrowsAsync<InvalidValueException>(() => accounts.AddAsync(Values("Otro", kind, "Banco", followed: true), Ct));
        var fixedAmount = await Assert.ThrowsAsync<InvalidValueException>(() => accounts.UpdateAsync(loan.Id, Values("Préstamo", kind, "Banco", fixedAmount: 500m), Ct));

        Assert.Equal(("followsReturn", "fixedMonthlyContribution"), (followed.Field, fixedAmount.Field));
    }

    [Fact]
    public async Task Any_account_the_family_has_can_get_a_fixed_contribution_followed_or_not()
    {
        await using var db = await FreshAsync();

        var fund = await Accounts(db).AddAsync(Values("Fondo de emergencia", AccountKind.Savings, null, fixedAmount: 700_000m), Ct);

        Assert.Equal(((decimal?)700_000m, false), (fund.FixedMonthlyContribution, fund.FollowsReturn));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.001")] // 3 decimals
    public async Task A_fixed_contribution_is_more_than_0_with_at_most_2_decimals(string amount)
    {
        await using var db = await FreshAsync();
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Accounts(db).AddAsync(Values("Fondo", AccountKind.Savings, null, fixedAmount: value), Ct));

        Assert.Equal("fixedMonthlyContribution", refusal.Field);
    }

    [Fact]
    public async Task The_owner_is_an_active_member_though_an_edit_may_keep_one_deactivated_since()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct, "Ana");
        var beto = await TestData.SavedMemberAsync(db, Ct, "Beto");
        var accounts = Accounts(db);
        var fund = await accounts.AddAsync(Values("Fondo", AccountKind.Investment, null, ana), Ct);
        await db.Members.Where(m => m.Id != Guid.Empty).ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, Now), Ct); // both leave

        var added = await Assert.ThrowsAsync<ConflictException>(() => accounts.AddAsync(Values("Otro", AccountKind.Investment, null, beto), Ct));
        var moved = await Assert.ThrowsAsync<ConflictException>(() => accounts.UpdateAsync(fund.Id, Values("Fondo", AccountKind.Investment, null, beto), Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => accounts.AddAsync(Values("Otro", AccountKind.Investment, null, Guid.CreateVersion7()), Ct));
        await accounts.UpdateAsync(fund.Id, Values("Fondo renombrado", AccountKind.Investment, null, ana), Ct); // kept

        Assert.All(new[] { added, moved, unknown }, c => Assert.Equal("ownerMemberId", c.Field));
        var saved = await db.Accounts.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("Fondo renombrado", (Guid?)ana), (saved.Name, saved.OwnerMemberId));
    }

    [Fact]
    public async Task Only_an_account_that_is_there_and_active_is_edited()
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);
        var cash = await accounts.AddAsync(Values("Efectivo", AccountKind.Cash, null), Ct);
        await accounts.ArchiveAsync(cash.Id, Ct);

        var archived = await Assert.ThrowsAsync<ConflictException>(() => accounts.UpdateAsync(cash.Id, Values("Caja", AccountKind.Cash, null), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => accounts.UpdateAsync(Guid.CreateVersion7(), Values("Caja", AccountKind.Cash, null), Ct));

        Assert.Equal("That account is archived: restore it first.", archived.Message);
        Assert.Equal("Efectivo", (await db.Accounts.AsNoTracking().SingleAsync(Ct)).Name);
    }

    // ---- Archiving and restoring

    [Fact]
    public async Task An_account_is_archived_only_once_its_latest_value_is_0()
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);
        var fund = await accounts.AddAsync(Values("Fondo", AccountKind.Investment, null, followed: true), Ct);
        await TestData.SavedAccountEntryAsync(db, fund.Id, new(2026, 1, 1), 0m, 1_000m, Ct);
        await TestData.SavedAccountEntryAsync(db, fund.Id, new(2026, 3, 1), 0m, 0m, Ct); // noted empty once
        await TestData.SavedAccountEntryAsync(db, fund.Id, new(2026, 6, 1), 1_100m, 0m, Ct); // but the latest holds money

        var refused = await Assert.ThrowsAsync<ConflictException>(() => accounts.ArchiveAsync(fund.Id, Ct));
        await TestData.SavedAccountEntryAsync(db, fund.Id, new(2026, 7, 1), 1_150m, -1_150m, Ct); // all taken out
        var archived = await accounts.ArchiveAsync(fund.Id, Ct);
        var again = await accounts.ArchiveAsync(fund.Id, Ct);

        Assert.Equal("An account is archived only once its latest value is 0: note its closing value first.", refused.Message);
        Assert.Equal((true, false), (archived, again));
        Assert.Equal(Now, (await db.Accounts.AsNoTracking().SingleAsync(Ct)).ArchivedAt);
    }

    [Fact]
    public async Task An_account_with_no_record_is_archived_and_restored()
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);
        var cash = await accounts.AddAsync(Values("Efectivo", AccountKind.Cash, null), Ct);

        var archived = await accounts.ArchiveAsync(cash.Id, Ct);
        var restored = await accounts.RestoreAsync(cash.Id, Ct);
        var again = await accounts.RestoreAsync(cash.Id, Ct);

        Assert.Equal((true, true, false), (archived, restored, again));
        Assert.Null((await db.Accounts.AsNoTracking().SingleAsync(Ct)).ArchivedAt);
    }

    [Fact]
    public async Task An_archived_account_frees_its_name_and_is_restored_only_once_it_is_free_again()
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);
        var old = await accounts.AddAsync(Values("Portafolio 1", AccountKind.Investment, "Fondora"), Ct);
        await accounts.ArchiveAsync(old.Id, Ct);
        await accounts.AddAsync(Values("portafolio 1", AccountKind.Investment, "Fondora"), Ct); // the name is free

        var refused = await Assert.ThrowsAsync<ConflictException>(() => accounts.RestoreAsync(old.Id, Ct));

        Assert.Equal("There's already an active account named 'Portafolio 1' at 'Fondora': rename one of them first.", refused.Message);
        Assert.Null(refused.Field);
        Assert.NotNull((await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == old.Id, Ct)).ArchivedAt);
    }

    [Fact]
    public async Task Archiving_or_restoring_an_account_that_isn_t_there_is_not_found()
    {
        await using var db = await FreshAsync();
        var accounts = Accounts(db);

        await Assert.ThrowsAsync<NotFoundException>(() => accounts.ArchiveAsync(Guid.CreateVersion7(), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => accounts.RestoreAsync(Guid.CreateVersion7(), Ct));
    }

    // ---- At the same moment

    [Fact]
    public async Task Archiving_waits_for_a_record_being_noted_and_then_counts_it()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var fund = await Accounts(db).AddAsync(Values("Fondo", AccountKind.Investment, null), Ct);
        var member = await TestData.SavedMemberAsync(db, Ct);

        // A record being noted: its insert holds the account's row (the foreign key's check) until it commits.
        await using var noting = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var note = await noting.Database.BeginTransactionAsync(Ct);
        await noting.Database.ExecuteSqlAsync(
            $"INSERT INTO account_entries (id, account_id, recorded_on, value_before, contribution, created_by) VALUES ({Guid.CreateVersion7()}, {fund.Id}, {new DateOnly(2026, 12, 1)}, 500, 0, {member})", Ct);

        await using var archivingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var archive = Accounts(archivingDb).ArchiveAsync(fund.Id, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR UPDATE", Ct);
        await note.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => archive); // 500 is left in it
        Assert.Null((await db.Accounts.AsNoTracking().SingleAsync(Ct)).ArchivedAt);
    }

    [Fact]
    public async Task An_edit_waits_for_an_archive_in_progress_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var cash = await Accounts(db).AddAsync(Values("Efectivo", AccountKind.Cash, null), Ct);

        await using var archivingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archiving = await archivingDb.Database.BeginTransactionAsync(Ct);
        await archivingDb.Database.ExecuteSqlAsync($"UPDATE accounts SET archived_at = now() WHERE id = {cash.Id}", Ct);

        await using var editingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var edit = Accounts(editingDb).UpdateAsync(cash.Id, Values("Caja", AccountKind.Cash, null), Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR NO KEY UPDATE", Ct);
        await archiving.CommitAsync(Ct);

        Assert.Equal("That account is archived: restore it first.", (await Assert.ThrowsAsync<ConflictException>(() => edit)).Message);
        Assert.Equal("Efectivo", (await db.Accounts.AsNoTracking().SingleAsync(Ct)).Name);
    }

    [Fact]
    public async Task Giving_an_account_to_a_member_being_deactivated_waits_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var ana = await TestData.SavedMemberAsync(db, Ct, "Ana");

        await using var deactivatingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var deactivating = await deactivatingDb.Database.BeginTransactionAsync(Ct);
        await deactivatingDb.Database.ExecuteSqlAsync($"UPDATE members SET deactivated_at = now() WHERE id = {ana}", Ct);

        await using var addingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var add = Accounts(addingDb).AddAsync(Values("Fondo", AccountKind.Investment, null, ana), Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR SHARE", Ct);
        await deactivating.CommitAsync(Ct);

        Assert.Equal("ownerMemberId", (await Assert.ThrowsAsync<ConflictException>(() => add)).Field);
        Assert.False(await db.Accounts.AnyAsync(Ct));
    }

    [Fact]
    public async Task Of_two_restores_at_once_only_the_first_restores()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var accounts = Accounts(db);
        var cash = await accounts.AddAsync(Values("Efectivo", AccountKind.Cash, null), Ct);
        await accounts.ArchiveAsync(cash.Id, Ct);

        // The first restore, in progress: it has brought the account back but not committed.
        await using var firstDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var first = await firstDb.Database.BeginTransactionAsync(Ct);
        await firstDb.Database.ExecuteSqlAsync($"UPDATE accounts SET archived_at = NULL WHERE id = {cash.Id}", Ct);

        await using var secondDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var second = Accounts(secondDb).RestoreAsync(cash.Id, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "UPDATE", Ct);
        await first.CommitAsync(Ct);

        Assert.False(await second); // nothing left to restore: no second audit line
    }

    [Fact]
    public void Only_the_names_index_refusing_a_name_is_a_name_taken()
    {
        Assert.True(WealthAccounts.IsNameTaken(Postgres(PostgresErrorCodes.UniqueViolation, "ix_accounts_institution_name")));
        Assert.False(WealthAccounts.IsNameTaken(Postgres(PostgresErrorCodes.UniqueViolation, "pk_accounts"))); // another unique index
        Assert.False(WealthAccounts.IsNameTaken(Postgres(PostgresErrorCodes.CheckViolation, "ix_accounts_institution_name")));
        Assert.False(WealthAccounts.IsNameTaken(new InvalidOperationException()));
        Assert.False(WealthAccounts.IsNameTaken(null));

        static PostgresException Postgres(string sqlState, string constraint) =>
            new("refused", "ERROR", "ERROR", sqlState, constraintName: constraint);
    }

    private static AccountValues Values(
        string? name, AccountKind kind, string? institution, Guid? owner = null, bool followed = false, decimal? fixedAmount = null) =>
        new(name, kind, institution, owner, followed, fixedAmount);

    private WealthAccounts Accounts(BudgetDbContext db) => new(db, _time);

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
