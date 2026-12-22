using System.Globalization;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Import;
using BudgetManager.Infrastructure.Movements;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Import;

/// <summary>
/// The spreadsheet history's import (#27, D30), each test on a fresh database with Ana and Luis. Today is 19 December
/// 2026; the file is <see cref="ImportSamples.Valid"/> (made up, D12).
/// </summary>
public class HistoryImportTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly January = new(2026, 1, 1);
    private static readonly DateOnly February = new(2026, 2, 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task An_empty_history_gets_the_whole_file_in_its_order_logged_by_the_member_named()
    {
        var (database, ana, luis) = await FamilyAsync();
        await using var db = Db(database);

        var summary = await Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);

        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(
            new ImportSummary(January, February, "Ana", new(2, 0), new(4, 0), new(4, 0), [], 4, 5_500_000m, 4, 4, 96_550.5m, Saved: true),
            summary with { OpeningBalances = [] });
        Assert.Empty(summary.OpeningBalances);
        var tree = await TreeAsync(db);
        Assert.Equal(["Hogar 0 150000.50", "Ahorros 1 0.00"], tree.Select(c => $"{c.Name} {c.SortOrder} {c.OpeningBalance.ToString("F2", CultureInfo.InvariantCulture)}"));
        Assert.Equal(["Comida 0: Mercado 0, Frutas 1", "Casa 1: Arriendo 0"], Concepts(tree[0]));
        Assert.Equal(["Fondo 0: Cuenta 0", "Metas 1: "], Concepts(tree[1]));
        Assert.All(tree, c => Assert.Equal(Now, c.CreatedAt));
        Assert.Equal(["#5BD46A", "#8FA3B8"], tree.Select(c => c.Color)); // each new one the next free colour (#91)

        var shares = await db.BudgetAllocations.OrderBy(a => a.Month).ThenByDescending(a => a.Share).ToListAsync(Ct);
        Assert.Equal(
            [(January, tree[0].Id, 0.8m), (January, tree[1].Id, 0.2m), (February, tree[0].Id, 0.75m), (February, tree[1].Id, 0.25m)],
            shares.Select(s => (s.Month, s.CategoryId, s.Share)));
        Assert.Equal<DateOnly?>(January, (await new Allocations(db, _time).MonthAsync(February, Ct)).BudgetStartsOn); // the opening balances land in January

        var income = await db.IncomeEntries.OrderBy(i => i.ReceivedOn).ThenByDescending(i => i.Amount).ToListAsync(Ct);
        Assert.Equal(
            [(ana, IncomeKind.Salary, January, 3_000_000m), (luis, IncomeKind.Salary, February, 2_000_000m), (ana, IncomeKind.Bonus, February, 400_000m),
             ((Guid?)null, IncomeKind.Other, February, 100_000m)],
            income.Select(i => (i.MemberId, i.Kind, i.ReceivedOn, i.Amount)));
        Assert.All(income, i => Assert.Equal((ana, (string?)null, 7), (i.CreatedBy, i.Description, i.Id.Version)));
        Assert.Equal([Now, Now.AddTicks(10), Now.AddTicks(20), Now.AddTicks(30)], income.Select(i => i.CreatedAt).Order()); // now, a microsecond apart

        var rubros = tree.SelectMany(c => c.Concepts).SelectMany(k => k.Rubros).ToDictionary(r => r.Name, r => r.Id);
        var movements = await db.Movements.OrderBy(m => m.OccurredOn).ThenBy(m => m.Amount).ToListAsync(Ct);
        Assert.Equal(
            [(rubros["Cuenta"], January, 50m), (rubros["Mercado"], new DateOnly(2026, 1, 5), 85_000m), (rubros["Arriendo"], new DateOnly(2026, 1, 31), -1_000m),
             (rubros["Frutas"], new DateOnly(2026, 2, 28), 12_500.5m)],
            movements.Select(m => (m.RubroId, m.OccurredOn, m.Amount)));
        Assert.All(movements, m => Assert.Equal((MovementSource.Import, ana, (string?)null, (string?)null, (DateTimeOffset?)null, 7),
            (m.Source, m.CreatedBy, m.Merchant, m.Note, m.UpdatedAt, m.Id.Version)));
        Assert.Equal([Now, Now.AddTicks(10), Now.AddTicks(20), Now.AddTicks(30)], movements.Select(m => m.CreatedAt).Order());
    }

    [Fact]
    public async Task The_active_tree_is_matched_by_name_and_takes_the_file_s_balances_and_order()
    {
        var (database, _, _) = await FamilyAsync();
        Guid hogar, comida, mercado, viajes, otros, panaderia, archivedAhorros, archivedCasa, archivedFrutas;
        await using (var setup = Db(database))
        {
            var viajesCategory = new Category { Name = "Viajes", SortOrder = 0, Color = "#7FB2FF" };
            var hogarCategory = new Category { Name = "hogar", SortOrder = 1, OpeningBalance = 0m, Color = "#5BD46A" };
            var otrosConcept = new Concept { Category = hogarCategory, Name = "Otros", SortOrder = 0 };
            var comidaConcept = new Concept { Category = hogarCategory, Name = "COMIDA", SortOrder = 1 };
            var casaArchived = new Concept { Category = hogarCategory, Name = "Casa", SortOrder = 2, ArchivedAt = Now.AddDays(-1) };
            var panaderiaRubro = new Rubro { Concept = comidaConcept, Name = "Panadería", SortOrder = 0 };
            var mercadoRubro = new Rubro { Concept = comidaConcept, Name = "mercado", SortOrder = 1 };
            var frutasAccented = new Rubro { Concept = comidaConcept, Name = "Frutás", SortOrder = 3 }; // accents count: not the file's "Frutas"
            var frutasArchived = new Rubro { Concept = comidaConcept, Name = "Frutas", SortOrder = 4, ArchivedAt = Now.AddDays(-1) };
            var ahorrosArchived = new Category { Name = "Ahorros", SortOrder = 2, OpeningBalance = 9m, ArchivedAt = Now.AddDays(-1) };
            setup.AddRange(viajesCategory, otrosConcept, casaArchived, panaderiaRubro, mercadoRubro, frutasAccented, frutasArchived, ahorrosArchived);
            await setup.SaveChangesAsync(Ct);
            (hogar, comida, mercado, viajes, otros, panaderia) =
                (hogarCategory.Id, comidaConcept.Id, mercadoRubro.Id, viajesCategory.Id, otrosConcept.Id, panaderiaRubro.Id);
            (archivedAhorros, archivedCasa, archivedFrutas) = (ahorrosArchived.Id, casaArchived.Id, frutasArchived.Id);
        }

        await using var db = Db(database);
        var summary = await Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);

        Assert.Equal((new TreeTally(1, 1), new TreeTally(3, 1), new TreeTally(3, 1)), (summary.Categories, summary.Concepts, summary.Rubros));
        Assert.Equal([new OpeningBalanceChange("hogar", 0m, 150_000.5m)], summary.OpeningBalances);
        var tree = await TreeAsync(db);
        Assert.Equal(["hogar 0 150000.50", "Ahorros 1 0.00", "Viajes 2 0.00"], tree.Select(c => $"{c.Name} {c.SortOrder} {c.OpeningBalance.ToString("F2", CultureInfo.InvariantCulture)}"));
        Assert.Equal((hogar, viajes), (tree[0].Id, tree[2].Id));
        Assert.Equal(["#5BD46A", "#8FA3B8", "#7FB2FF"], tree.Select(c => c.Color)); // matched keep theirs; a new one, the first free (#91)
        Assert.Equal(["COMIDA 0: mercado 0, Frutas 1, Panadería 2, Frutás 3", "Casa 1: Arriendo 0", "Otros 2: "], Concepts(tree[0]));
        Assert.Equal((comida, mercado, panaderia, otros), (tree[0].Concepts[0].Id, tree[0].Concepts[0].Rubros[0].Id, tree[0].Concepts[0].Rubros[2].Id, tree[0].Concepts[2].Id));
        Assert.Equal(85_000m, await db.Movements.Where(m => m.RubroId == mercado).SumAsync(m => m.Amount, Ct));

        // Archived items aren't matched: new ones are made, and the archived ones stay as they were.
        Assert.DoesNotContain(tree[1].Id, new[] { archivedAhorros });
        Assert.DoesNotContain(tree[0].Concepts[1].Id, new[] { archivedCasa });
        Assert.DoesNotContain(tree[0].Concepts[0].Rubros[1].Id, new[] { archivedFrutas });
        Assert.Equal(new { OpeningBalance = 9m, SortOrder = 2 }, await db.Categories.Where(c => c.Id == archivedAhorros).Select(c => new { c.OpeningBalance, c.SortOrder }).SingleAsync(Ct));
        Assert.Equal(2, await db.Concepts.Where(c => c.Id == archivedCasa).Select(c => c.SortOrder).SingleAsync(Ct));
        Assert.Equal(4, await db.Rubros.Where(r => r.Id == archivedFrutas).Select(r => r.SortOrder).SingleAsync(Ct));
    }

    [Fact]
    public async Task A_matched_category_with_the_file_s_balance_already_is_no_change()
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        await TestData.SavedCategoryAsync(db, "AHORROS", 0, Ct, opening: 0m);

        var summary = await Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);

        Assert.Equal(new TreeTally(1, 1), summary.Categories);
        Assert.Empty(summary.OpeningBalances);
    }

    [Fact]
    public async Task A_dry_run_checks_everything_and_saves_nothing()
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        await TestData.SavedCategoryAsync(db, "Hogar", 5, Ct, opening: 7m);

        var summary = await Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: true, Ct);

        Assert.Equal((false, 4, new TreeTally(1, 1)), (summary.Saved, summary.Movements, summary.Categories));
        Assert.Equal([new OpeningBalanceChange("Hogar", 7m, 150_000.5m)], summary.OpeningBalances);
        await using var after = Db(database);
        Assert.Equal(new { Name = "Hogar", SortOrder = 5, OpeningBalance = 7m }, await after.Categories.Select(c => new { c.Name, c.SortOrder, c.OpeningBalance }).SingleAsync(Ct));
        Assert.False(await after.Concepts.AnyAsync(Ct) || await after.BudgetAllocations.AnyAsync(Ct) || await after.IncomeEntries.AnyAsync(Ct) || await after.Movements.AnyAsync(Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Income_on_the_last_day_imported_is_refused_and_nothing_changes()
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        await TestData.SavedIncomeAsync(db, new DateOnly(2026, 2, 28), 1m, Ct);

        await RefusedForHistoryAsync(db, income: 1, movements: 0, months: 0);
    }

    [Fact]
    public async Task A_movement_long_before_is_refused_and_nothing_changes()
    {
        var (database, ana, _) = await FamilyAsync();
        await using var db = Db(database);
        var rubro = TestData.Rubro(db);
        await db.SaveChangesAsync(Ct);
        db.Movements.Add(new Movement { RubroId = rubro.Id, OccurredOn = new DateOnly(2025, 6, 1), Amount = 1m, CreatedBy = ana });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        await RefusedForHistoryAsync(db, income: 0, movements: 1, months: 0);
    }

    [Fact]
    public async Task Shares_saved_for_an_earlier_month_are_refused_and_nothing_changes()
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        var (one, other) = (await TestData.SavedCategoryAsync(db, "Una", 0, Ct), await TestData.SavedCategoryAsync(db, "Otra", 1, Ct));
        db.BudgetAllocations.AddRange(
            new BudgetAllocation { Month = new DateOnly(2025, 1, 1), CategoryId = one, Share = 1m },
            new BudgetAllocation { Month = new DateOnly(2025, 1, 1), CategoryId = other, Share = 0m });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        await RefusedForHistoryAsync(db, income: 0, movements: 0, months: 1);
    }

    [Fact]
    public async Task What_comes_after_the_last_month_stays_as_it_is()
    {
        var (database, ana, _) = await FamilyAsync();
        await using var db = Db(database);
        var rubro = TestData.Rubro(db);
        await db.SaveChangesAsync(Ct);
        db.Movements.Add(new Movement { RubroId = rubro.Id, OccurredOn = new DateOnly(2026, 3, 1), Amount = 1m, CreatedBy = ana });
        db.BudgetAllocations.Add(new BudgetAllocation { Month = new DateOnly(2026, 3, 1), CategoryId = rubro.Concept.CategoryId, Share = 1m });
        await db.SaveChangesAsync(Ct);
        await TestData.SavedIncomeAsync(db, new DateOnly(2026, 3, 1), 1m, Ct);

        await Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);

        Assert.Equal((5, 5, 5), (await db.Movements.CountAsync(Ct), await db.IncomeEntries.CountAsync(Ct), await db.BudgetAllocations.CountAsync(Ct)));
    }

    [Theory]
    [InlineData("Zed", "--by", "No active member is named 'Zed'.")]
    [InlineData("ana", "--by", "No active member is named 'ana'.")] // member names match exactly, as everywhere in the app
    [InlineData("Old", "--by", "No active member is named 'Old'.")]
    [InlineData(" ", "--by", "A member name needs 1 to 100 characters, none of them hidden (control or zero-width characters).")]
    public async Task The_member_it_is_logged_by_must_be_active(string by, string field, string message)
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Import(db).ApplyAsync(ImportSamples.Valid(), by, dryRun: false, Ct));

        Assert.Equal((field, message), (refusal.Field, refusal.Message));
        Assert.False(await db.Categories.AnyAsync(Ct));
    }

    [Theory]
    [InlineData("Zed")]
    [InlineData("Old")]
    public async Task Every_earner_must_be_an_active_member(string earner)
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        var file = ImportSamples.Valid();
        file = file with { Income = [file.Income![0], file.Income[1] with { Earner = earner }] };

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Import(db).ApplyAsync(file, "Ana", dryRun: false, Ct));

        Assert.Equal(("income[1].earner", $"No active member is named '{earner}'."), (refusal.Field, refusal.Message));
        Assert.False(await db.Categories.AnyAsync(Ct));
    }

    [Fact]
    public async Task An_import_waits_for_a_write_in_progress_and_then_sees_it()
    {
        var (database, ana, _) = await FamilyAsync();
        Guid rubro;
        await using (var setup = Db(database))
        {
            rubro = TestData.Rubro(setup).Id;
            await setup.SaveChangesAsync(Ct);
        }

        // Someone logs a January movement in the app, not yet committed: the import's check can't see it yet.
        await using var other = Db(database);
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        other.Movements.Add(new Movement { RubroId = rubro, OccurredOn = January, Amount = 1m, CreatedBy = ana });
        await other.SaveChangesAsync(Ct);

        await using var db = Db(database);
        var import = Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "LOCK TABLE categories", Ct);
        await otherTransaction.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => import);
        Assert.Equal(1, await db.Movements.CountAsync(Ct));
    }

    [Fact]
    public async Task A_day_s_rows_show_top_down_as_in_the_sheet()
    {
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
        var day = new DateOnly(2026, 1, 9);
        decimal[] amounts = [8m, 3m, 5m, 1m, 7m, 2m, 6m, 4m];
        var file = ImportSamples.Valid() with
        {
            Income = [.. amounts.Select(a => new ImportIncomeRequest(null, IncomeKind.Other, day, a))],
            Movements = [.. amounts.Select(a => new ImportMovementRequest("Hogar", "Comida", "Mercado", day, a))],
        };

        await Import(db).ApplyAsync(file, "Ana", dryRun: false, Ct);

        // Movimientos shows a day newest first (the list reversed), Ingresos oldest first (as listed).
        Assert.Equal(amounts, (await new MovementLedger(db, _time).MonthAsync(January, Guid.Empty, Ct)).Movements.Select(m => m.Amount).Reverse());
        Assert.Equal(amounts, (await new IncomeEntries(db, _time).MonthAsync(January, Ct)).Entries.Select(e => e.Amount));
    }

    [Fact]
    public async Task An_import_waits_at_most_5_seconds_for_a_write_then_says_run_it_again()
    {
        var (database, ana, _) = await FamilyAsync();
        Guid rubro;
        await using (var setup = Db(database))
        {
            rubro = TestData.Rubro(setup).Id;
            await setup.SaveChangesAsync(Ct);
        }

        // Someone's save is still open (a December movement, which wouldn't even stop the import).
        await using var other = Db(database);
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        other.Movements.Add(new Movement { RubroId = rubro, OccurredOn = new DateOnly(2026, 12, 1), Amount = 1m, CreatedBy = ana });
        await other.SaveChangesAsync(Ct);

        await using var db = Db(database);
        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct));

        Assert.Equal("The app was busy (someone was saving at that moment), so nothing could be imported. Run it again.", refusal.Message);
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(refusal.InnerException).SqlState);
        await otherTransaction.CommitAsync(Ct);
        Assert.False(await db.Categories.AnyAsync(c => c.Name == "Hogar", Ct));
    }

    [Fact]
    public async Task A_deadlock_with_an_edit_in_the_app_is_refused_as_busy_and_the_edit_goes_through()
    {
        var (database, _, _) = await FamilyAsync();
        await using var setup = Db(database);
        var hogar = await TestData.SavedCategoryAsync(setup, "Hogar", 0, Ct, opening: 0m); // the import will update it

        // An admin's save holds the category's row (as Presupuesto's does, D17) and is about to write. Only the import
        // looks for the deadlock (after 3 s, before its 5 s lock timeout), so it is the one refused, however slow the machine.
        await using var other = Db(database);
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SET LOCAL deadlock_timeout = '60s'", Ct);
        await other.Database.ExecuteSqlAsync($"SELECT id FROM categories WHERE id = {hogar} FOR SHARE", Ct);

        await using var db = Db(new NpgsqlConnectionStringBuilder(database) { Options = "-c deadlock_timeout=3s" }.ConnectionString);
        var import = Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "UPDATE categories", Ct); // the import waits for the row
        var edit = other.Database.ExecuteSqlAsync($"DELETE FROM budget_allocations WHERE month = {new DateOnly(2027, 1, 1)}", Ct); // and the edit for the import

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => import);
        await edit;
        await otherTransaction.CommitAsync(Ct);

        Assert.Equal("The app was busy (someone was saving at that moment), so nothing could be imported. Run it again.", refusal.Message);
        Assert.Equal(PostgresErrorCodes.DeadlockDetected, Assert.IsType<PostgresException>(refusal.InnerException).SqlState);
        Assert.Equal(0m, await db.Categories.Where(c => c.Id == hogar).Select(c => c.OpeningBalance).SingleAsync(Ct));
    }

    [Theory]
    [InlineData("ix_categories_name", "category")]
    [InlineData("ix_concepts_category_id_name", "concept")]
    [InlineData("ix_rubros_concept_id_name", "rubro")]
    [InlineData("pk_concepts", null)]
    [InlineData("", null)]
    public async Task A_name_the_database_finds_taken_is_refused_clearly(string constraint, string? level)
    {
        // The database's collation sees two names as one where the import's comparison didn't (a server without ICU):
        // made to happen here by a trigger that fails the way the unique index would.
        var (database, _, _) = await FamilyAsync();
        await using var db = Db(database);
#pragma warning disable EF1003 // the constraint name is one of the test's own constants; a function body can't take parameters
        await db.Database.ExecuteSqlRawAsync(
            "CREATE FUNCTION clash_test_names() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            $"RAISE unique_violation USING MESSAGE = 'made-up clash'{(constraint.Length > 0 ? $", CONSTRAINT = '{constraint}'" : "")}; END $$; " +
            "CREATE TRIGGER clash_test_names BEFORE INSERT ON concepts FOR EACH ROW EXECUTE FUNCTION clash_test_names();",
            Ct);
#pragma warning restore EF1003

        var import = Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct);

        if (level is null)
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => import); // another clash isn't about names: it stays a database error
        }
        else
        {
            var refusal = await Assert.ThrowsAsync<ConflictException>(() => import);
            Assert.Equal(
                $"A {level} name in the file clashes with another one under the same parent, in the file or already in the app, that looks " +
                "the same but is written differently (an accent typed as a separate mark, say): rename one of them.",
                refusal.Message);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(refusal.InnerException).SqlState);
        }

        Assert.False(await db.Categories.AnyAsync(Ct));
    }

    [Fact]
    public async Task A_file_is_required()
    {
        await using var db = Db(postgres.ConnectionString);

        await Assert.ThrowsAsync<ArgumentNullException>(() => Import(db).ApplyAsync(null!, "Ana", dryRun: false, Ct));
    }

    private async Task RefusedForHistoryAsync(BudgetDbContext db, int income, int movements, int months)
    {
        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Import(db).ApplyAsync(ImportSamples.Valid(), "Ana", dryRun: false, Ct));

        Assert.Equal(
            $"The app already has {income} income entries, {movements} movements and {months} months of saved shares dated on or before 2026-02-28: " +
            "the import only fills a history that is empty up to there.",
            refusal.Message);
        Assert.False(await db.Categories.AnyAsync(c => c.Name == "Hogar" || c.Name == "Ahorros", Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    private HistoryImport Import(BudgetDbContext db) => new(db, _time);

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

    /// <summary>The active tree in the family's order.</summary>
    private static Task<List<Category>> TreeAsync(BudgetDbContext db) =>
        db.Categories.AsNoTracking().Where(c => c.ArchivedAt == null).OrderBy(c => c.SortOrder)
            .Include(c => c.Concepts.Where(k => k.ArchivedAt == null).OrderBy(k => k.SortOrder))
            .ThenInclude(k => k.Rubros.Where(r => r.ArchivedAt == null).OrderBy(r => r.SortOrder))
            .ToListAsync(Ct);

    private static IEnumerable<string> Concepts(Category category) =>
        category.Concepts.Select(k => $"{k.Name} {k.SortOrder}: {string.Join(", ", k.Rubros.Select(r => $"{r.Name} {r.SortOrder}"))}");
}
