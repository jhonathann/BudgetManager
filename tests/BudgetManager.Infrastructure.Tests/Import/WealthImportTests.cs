using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Import;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Import;

/// <summary>
/// The wealth history's import (#182), each test on a fresh database with Ana and Luis. Today is 19 December 2026; the
/// file is <see cref="WealthImportSamples.Valid"/> (made up, D12).
/// </summary>
public class WealthImportTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task An_app_without_accounts_gets_the_whole_file_logged_by_the_member_named()
    {
        var (database, ana, luis) = await FamilyAsync();
        await using var db = Db(database);

        var summary = await Import(db).ApplyAsync(WealthImportSamples.Valid(), "Luis", dryRun: false, Ct);

        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(("Luis", true), (summary.LoggedBy, summary.Saved));
        AccountRecord[] fund = [new(new(2025, 1, 1), 0m, 1_000_000m), new(new(2025, 7, 1), 1_050_000.5m, -50_000.5m), new(new(2026, 1, 1), 1_100_000m, 0m)];
        AccountRecord[] house = [new(new(2026, 1, 1), 300_000_000m, 0m)];
        Assert.Equal(
            [
                new ImportedAccount("Fondo A", AccountKind.Investment, "Banco Uno", "Ana", true, 3, new(2025, 1, 1), new(2026, 1, 1), Returns.Of(fund)),
                new ImportedAccount("Casa", AccountKind.Asset, null, null, false, 1, new(2026, 1, 1), new(2026, 1, 1), Returns.Of(house)),
            ],
            summary.Accounts);
        Assert.Equal(Returns.Of(fund), summary.Followed); // the house isn't followed

        var accounts = await db.Accounts.AsNoTracking().OrderByDescending(a => a.Name).ToListAsync(Ct);
        Assert.Equal(
            [("Fondo A", AccountKind.Investment, "Banco Uno", (Guid?)ana, true, (decimal?)null, Now, (DateTimeOffset?)null), ("Casa", AccountKind.Asset, null, null, false, null, Now, null)],
            accounts.Select(a => (a.Name, a.Kind, a.Institution, a.OwnerMemberId, a.FollowsReturn, a.FixedMonthlyContribution, a.CreatedAt, a.ArchivedAt)));
        var entries = await db.AccountEntries.AsNoTracking().OrderBy(e => e.RecordedOn).ToListAsync(Ct);
        Assert.Equal(fund, entries.Where(e => e.AccountId == accounts[0].Id).Select(e => e.Record));
        Assert.Equal(house, entries.Where(e => e.AccountId == accounts[1].Id).Select(e => e.Record));
        Assert.All(entries, e => Assert.Equal((luis, Now, 7), (e.CreatedBy, e.CreatedAt, e.Id.Version)));
    }

    [Fact]
    public async Task A_dry_run_checks_everything_and_saves_nothing()
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);

        var summary = await Import(db).ApplyAsync(WealthImportSamples.Valid(), "Ana", dryRun: true, Ct);

        Assert.Equal((false, 2), (summary.Saved, summary.Accounts.Count));
        await NothingSavedAsync(database);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_app_with_any_account_even_archived_is_refused_and_nothing_changes(bool archived)
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        db.Accounts.Add(new Account { Name = "Cuenta", Kind = AccountKind.Bank, ArchivedAt = archived ? Now : null });
        await db.SaveChangesAsync(Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Import(db).ApplyAsync(WealthImportSamples.Valid(), "Ana", dryRun: false, Ct));

        Assert.Equal("The app already has 1 accounts (archived ones count): the import only fills an empty «Patrimonio».", refusal.Message);
        Assert.Equal("Cuenta", await db.Accounts.Select(a => a.Name).SingleAsync(Ct));
        Assert.False(await db.AccountEntries.AnyAsync(Ct));
    }

    [Theory]
    [InlineData("Zed", "Ana", "--by", "Zed")]
    [InlineData("Old", "Ana", "--by", "Old")]
    [InlineData("Ana", "Old", "accounts[0].owner", "Old")]
    [InlineData("Ana", "ana", "accounts[0].owner", "ana")] // member names match exactly, as everywhere in the app
    public async Task The_owners_and_the_member_it_is_logged_by_must_be_active(string by, string owner, string field, string name)
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        var file = WealthImportSamples.Valid();
        file = new WealthImportRequest([file.Accounts![0] with { Owner = owner }, file.Accounts[1]]);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Import(db).ApplyAsync(file, by, dryRun: false, Ct));

        Assert.Equal((field, $"No active member is named '{name}'."), (refusal.Field, refusal.Message));
        await NothingSavedAsync(database);
    }

    [Fact]
    public async Task An_import_waits_for_an_account_being_added_and_then_sees_it()
    {
        var (database, _, _) = await FamilyAsync();
        await using var other = Db(database);
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        other.Accounts.Add(new Account { Name = "Cuenta", Kind = AccountKind.Bank });
        await other.SaveChangesAsync(Ct);

        await using var db = Db(database);
        var import = Import(db).ApplyAsync(WealthImportSamples.Valid(), "Ana", dryRun: false, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "LOCK TABLE accounts", Ct);
        await otherTransaction.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => import);
        Assert.Equal(1, await db.Accounts.CountAsync(Ct));
    }

    [Theory]
    [InlineData("ix_accounts_institution_name", true)]
    [InlineData("pk_accounts", false)]
    public async Task A_name_the_database_finds_taken_is_refused_clearly(string constraint, bool name)
    {
        // As in HistoryImportTests: the database sees two names as one where the file's check didn't.
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
#pragma warning disable EF1003 // the constraint name is one of the test's own constants; a function body can't take parameters
        await db.Database.ExecuteSqlRawAsync(
            "CREATE FUNCTION clash_test_names() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            $"RAISE unique_violation USING MESSAGE = 'made-up clash', CONSTRAINT = '{constraint}'; END $$; " +
            "CREATE TRIGGER clash_test_names BEFORE INSERT ON accounts FOR EACH ROW EXECUTE FUNCTION clash_test_names();",
            Ct);
#pragma warning restore EF1003

        var import = Import(db).ApplyAsync(WealthImportSamples.Valid(), "Ana", dryRun: false, Ct);

        if (name)
        {
            var refusal = await Assert.ThrowsAsync<ConflictException>(() => import);
            Assert.StartsWith("Two account names of one institution in the file look the same but are written differently", refusal.Message, StringComparison.Ordinal);
            Assert.IsType<PostgresException>(refusal.InnerException);
        }
        else
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => import); // another clash isn't about names: it stays a database error
        }

        await NothingSavedAsync(database);
    }

    [Fact]
    public async Task A_file_is_required()
    {
        await using var db = Db(postgres.ConnectionString);

        await Assert.ThrowsAsync<ArgumentNullException>(() => Import(db).ApplyAsync(null!, "Ana", dryRun: false, Ct));
    }

    private static async Task NothingSavedAsync(string database)
    {
        await using var after = Db(database);
        Assert.False(await after.Accounts.AnyAsync(Ct) || await after.AccountEntries.AnyAsync(Ct));
    }

    private WealthImport Import(BudgetDbContext db) => new(db, _time);

    private static BudgetDbContext Db(string database) => new(BudgetDatabase.CreateOptions(database));

    /// <summary>A fresh database with Ana and Luis, and Old, deactivated.</summary>
    private async Task<(string Database, Guid Ana, Guid Luis)> FamilyAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = Db(database);
        var (ana, luis) = (new Member { DisplayName = "Ana" }, new Member { DisplayName = "Luis" });
        db.Members.AddRange(ana, luis, new Member { DisplayName = "Old", DeactivatedAt = Now });
        await db.SaveChangesAsync(Ct);
        return (database, ana.Id, luis.Id);
    }
}
