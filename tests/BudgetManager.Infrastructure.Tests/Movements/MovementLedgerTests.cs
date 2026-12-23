using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Movements;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Movements;

/// <summary>Movements (D17, #24), each test on a fresh database. Today is 19 December 2026; names and amounts are made up (D12).</summary>
public class MovementLedgerTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task A_month_lists_what_happened_in_it_in_order_with_its_total()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var ledger = Ledger(db);
        await ledger.AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), 85_000m, "Plaza", null), ana, Ct);
        await ledger.AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 1), 40_000.5m, null, "Mercado de la semana"), ana, Ct);
        await ledger.AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 31), -5_000m, "Plaza", "Devolución"), ana, Ct); // a refund
        await ledger.AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 11, 30), 777m, null, null), ana, Ct);                 // November
        await ledger.AddAsync(Guid.CreateVersion7(), new(fruit, new(2027, 1, 1), 999m, null, null), ana, Ct);                   // January

        var december = await ledger.MonthAsync(new DateOnly(2026, 12, 1), Guid.Empty, Ct);

        Assert.Equal((new DateOnly(2026, 12, 1), 120_000.5m), (december.Month, december.Total));
        Assert.Equal([new DateOnly(2026, 12, 1), new(2026, 12, 15), new(2026, 12, 31)], december.Movements.Select(m => m.OccurredOn));
        var refund = december.Movements[2];
        Assert.Equal((fruit, -5_000m, "Plaza", "Devolución", MovementSource.Manual, ana, Now, (DateTimeOffset?)null),
            (refund.RubroId, refund.Amount, refund.Merchant, refund.Note, refund.Source, refund.CreatedBy, refund.CreatedAt, refund.UpdatedAt));
        Assert.Empty((await ledger.MonthAsync(new DateOnly(2026, 10, 1), Guid.Empty, Ct)).Movements);
    }

    [Fact]
    public async Task Recientes_are_the_last_four_rubros_the_member_logged_in_any_month_newest_first()
    {
        await using var db = await FreshAsync();
        var (ana, luis) = (await TestData.SavedMemberAsync(db, Ct), await TestData.SavedMemberAsync(db, Ct, "Luis"));
        var rubros = new Dictionary<string, Guid>();
        foreach (var name in new[] { "Frutas", "Pan", "Leche", "Queso", "Carne", "Vino", "Arroz" })
        {
            rubros[name] = await RubroAsync(db, name);
        }

        var ledger = Ledger(db);
        foreach (var (name, who, day) in new[]
        {
            ("Frutas", ana, 1), ("Pan", ana, 2), ("Leche", ana, 3), ("Frutas", ana, 4), ("Queso", ana, 5), ("Carne", ana, 6), ("Vino", luis, 7),
        })
        {
            await ledger.AddAsync(Guid.CreateVersion7(), new(rubros[name], new(2026, 11, day), 1_000m, null, null), who, Ct); // November: any month counts
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        db.Movements.Add(new Movement { RubroId = rubros["Arroz"], OccurredOn = new(2026, 12, 1), Amount = 1m, CreatedBy = ana, CreatedAt = _time.GetUtcNow(), Source = MovementSource.Import });
        await db.SaveChangesAsync(Ct); // imported, not logged in the app: it doesn't count

        var december = await ledger.MonthAsync(new DateOnly(2026, 12, 1), ana, Ct);

        Assert.Equal([rubros["Carne"], rubros["Queso"], rubros["Frutas"], rubros["Leche"]], december.RecentRubros); // Pan is fifth; Frutas once
        Assert.Equal([rubros["Vino"]], (await ledger.MonthAsync(new DateOnly(2026, 12, 1), luis, Ct)).RecentRubros);
    }

    [Fact]
    public async Task An_archived_rubro_leaves_recientes_and_the_next_one_takes_its_place()
    {
        await using var db = await FreshAsync();
        var ana = await TestData.SavedMemberAsync(db, Ct);
        var rubros = new List<Guid>();
        foreach (var name in new[] { "Frutas", "Pan", "Leche", "Queso", "Carne" })
        {
            rubros.Add(await RubroAsync(db, name));
            await Ledger(db).AddAsync(Guid.CreateVersion7(), new(rubros[^1], new(2026, 12, 1), 1_000m, null, null), ana, Ct);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        var carne = rubros[^1];
        await db.Rubros.Where(r => r.Id == carne).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, _time.GetUtcNow()), Ct);

        var december = await Ledger(db).MonthAsync(new DateOnly(2026, 12, 1), ana, Ct);
        Assert.Equal([rubros[3], rubros[2], rubros[1], rubros[0]], december.RecentRubros); // Carne, archived, is out: Frutas is back in
    }

    [Fact]
    public async Task Movements_on_the_same_day_are_listed_in_the_order_they_were_logged()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var ids = new List<Guid>();
        foreach (var amount in new[] { 3m, 1m, 2m })
        {
            ids.Add((await Ledger(db).AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), amount, null, null), ana, Ct)).Movement.Id);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(ids, (await Ledger(db).MonthAsync(new DateOnly(2026, 12, 1), Guid.Empty, Ct)).Movements.Select(m => m.Id));
    }

    [Fact]
    public async Task Merchant_and_note_are_trimmed_and_empty_ones_are_none()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));

        var (added, created) = await Ledger(db).AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), 85_000m, "  Plaza ", "   "), ana, Ct);

        Assert.Equal((true, "Plaza", (string?)null), (created, added.Merchant, added.Note));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData("amount", "zero")]
    [InlineData("occurredOn", "a typo for 2026")]
    [InlineData("merchant", "too long")]
    [InlineData("note", "too long")]
    [InlineData("note", "a control character")]
    public async Task Values_that_break_the_rules_are_refused_at_their_field(string field, string breaks)
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var valid = new MovementValues(fruit, new(2026, 12, 15), 85_000m, null, null);
        var tooLong = new string('a', Notes.MaxLength + 1);
        var broken = (field, breaks) switch
        {
            ("amount", _) => valid with { Amount = 0m },
            ("occurredOn", _) => valid with { OccurredOn = new(2062, 12, 15) },
            ("merchant", _) => valid with { Merchant = tooLong },
            ("note", "too long") => valid with { Note = tooLong },
            ("note", _) => valid with { Note = "Plaza\u0000" }, // the database can't keep it
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        var added = await Assert.ThrowsAsync<InvalidValueException>(() => Ledger(db).AddAsync(Guid.CreateVersion7(), broken, ana, Ct));
        var (saved, _) = await Ledger(db).AddAsync(Guid.CreateVersion7(), valid, ana, Ct);
        var edited = await Assert.ThrowsAsync<InvalidValueException>(() => Ledger(db).UpdateAsync(saved.Id, broken, Ct));

        Assert.Equal((field, field), (added.Field, edited.Field));
    }

    [Fact]
    public async Task Sending_a_new_movement_again_saves_nothing_new()
    {
        // A retry after the first answer was lost, or the offline outbox replaying it (D6): same id, same values.
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var id = Guid.CreateVersion7();
        var values = new MovementValues(fruit, new(2026, 12, 15), 85_000m, " Plaza", null);
        _time.Advance(TimeSpan.FromTicks(1_234_567)); // not a whole microsecond: PostgreSQL keeps µs

        var first = await Ledger(db).AddAsync(id, values, ana, Ct);
        _time.Advance(TimeSpan.FromMinutes(1));
        var again = await Ledger(db).AddAsync(id, values, ana, Ct);

        Assert.Equal((true, false), (first.Created, again.Created));
        Assert.Equal(first.Movement, again.Movement);
        Assert.Single(await db.Movements.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task An_id_taken_by_other_values_is_refused_at_the_id()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var id = Guid.CreateVersion7();
        await Ledger(db).AddAsync(id, new(fruit, new(2026, 12, 15), 85_000m, null, null), ana, Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Ledger(db).AddAsync(id, new(fruit, new(2026, 12, 15), 86_000m, null, null), ana, Ct));
        var merchant = await Assert.ThrowsAsync<ConflictException>(() => Ledger(db).AddAsync(id, new(fruit, new(2026, 12, 15), 85_000m, "Plaza Norte", null), ana, Ct));

        Assert.Equal(("A movement with this id is already saved, with other values.", "id"), (refusal.Message, refusal.Field));
        Assert.Equal("id", merchant.Field); // only the merchant differs: another movement
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_racing_another_with_the_same_id_answers_with_that_one_or_asks_to_try_again(bool deletedMeanwhile)
    {
        // Two sends of one movement at once (a retry, or the outbox): the other saves just before this one, which clashes.
        var database = await postgres.CreateDatabaseAsync();
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fruit) = (await TestData.SavedMemberAsync(other, Ct), await RubroAsync(other, "Frutas"));
        var id = Guid.CreateVersion7();
        var values = new MovementValues(fruit, new(2026, 12, 15), 85_000m, null, null);
        var race = new RaceOnSave(() => Ledger(other).AddAsync(id, values, ana, Ct), deletedMeanwhile ? () => Ledger(other).DeleteAsync(id, Ct) : null);
        await using var db = new BudgetDbContext(new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database)).AddInterceptors(race).Options);

        if (deletedMeanwhile)
        {
            var refusal = await Assert.ThrowsAsync<ConflictException>(() => Ledger(db).AddAsync(id, values, ana, Ct));
            Assert.Equal(("The movement was deleted while this one was being saved; try again.", (string?)null), (refusal.Message, refusal.Field));
        }
        else
        {
            Assert.False((await Ledger(db).AddAsync(id, values, ana, Ct)).Created);
        }

        Assert.Equal(deletedMeanwhile ? 0 : 1, await other.Movements.CountAsync(m => m.Id == id, Ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_retry_after_its_rubro_was_archived_answers_with_the_movement_saved()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var id = Guid.CreateVersion7();
        var values = new MovementValues(fruit, new(2026, 12, 15), 85_000m, null, null);
        var first = await Ledger(db).AddAsync(id, values, ana, Ct);
        await db.Rubros.Where(r => r.Id == fruit).ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, Now), Ct);

        var again = await Ledger(db).AddAsync(id, values, ana, Ct); // the answer was lost; Frutas archived meanwhile

        Assert.Equal((false, first.Movement), (again.Created, again.Movement));
    }

    [Fact]
    public async Task Any_other_failure_to_save_passes_through_and_leaves_nothing_tracked()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var setup = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var (ana, fruit) = (await TestData.SavedMemberAsync(setup, Ct), await RubroAsync(setup, "Frutas"));
        await using var db = new BudgetDbContext(new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(database)).AddInterceptors(new FailSaves()).Options);

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => Ledger(db).AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), 100m, null, null), ana, Ct));

        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_new_movements_id_is_a_uuid_v7()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Ledger(db).AddAsync(Guid.NewGuid(), new(fruit, new(2026, 12, 15), 100m, null, null), ana, Ct));

        Assert.Equal("id", refusal.Field);
    }

    [Fact]
    public async Task A_new_movement_needs_an_active_rubro()
    {
        await using var db = await FreshAsync();
        var (ana, old) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Viejo", archived: true));

        var archived = await Assert.ThrowsAsync<ConflictException>(() => Ledger(db).AddAsync(Guid.CreateVersion7(), new(old, new(2026, 12, 15), 100m, null, null), ana, Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => Ledger(db).AddAsync(Guid.CreateVersion7(), new(Guid.CreateVersion7(), new(2026, 12, 15), 100m, null, null), ana, Ct));

        Assert.Equal(("Choose an active rubro.", "rubroId"), (archived.Message, archived.Field));
        Assert.Equal("rubroId", unknown.Field);
        Assert.False(await db.Movements.AnyAsync(Ct));
    }

    [Fact]
    public async Task Editing_replaces_every_value_and_notes_when()
    {
        await using var db = await FreshAsync();
        var (ana, fruit, meat) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"), await RubroAsync(db, "Carnes"));
        var (added, _) = await Ledger(db).AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), 85_000m, "Plaza", "Semana"), ana, Ct);
        _time.Advance(TimeSpan.FromHours(2));

        await Ledger(db).UpdateAsync(added.Id, new(meat, new(2026, 12, 14), -20_000.25m, null, " Corregido "), Ct);

        var saved = (await Ledger(db).MonthAsync(new DateOnly(2026, 12, 1), Guid.Empty, Ct)).Movements.Single();
        Assert.Equal((meat, new DateOnly(2026, 12, 14), -20_000.25m, (string?)null, "Corregido", ana, Now, (DateTimeOffset?)Now.AddHours(2)),
            (saved.RubroId, saved.OccurredOn, saved.Amount, saved.Merchant, saved.Note, saved.CreatedBy, saved.CreatedAt, saved.UpdatedAt));
    }

    [Fact]
    public async Task Editing_keeps_what_the_request_doesnt_carry()
    {
        // An imported movement (#27) with the account it was paid with: an edit here changes neither.
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var account = new BudgetManager.Domain.Accounts.Account { Name = "Cuenta de ahorros" };
        var imported = new Movement { RubroId = fruit, OccurredOn = new(2026, 12, 15), Amount = 85_000m, Source = MovementSource.Import, AccountId = account.Id, CreatedBy = ana };
        db.Accounts.Add(account);
        db.Movements.Add(imported);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        await Ledger(db).UpdateAsync(imported.Id, new(fruit, new(2026, 12, 16), 90_000m, null, null), Ct);

        var saved = await db.Movements.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((MovementSource.Import, (Guid?)account.Id, ana, 90_000m), (saved.Source, saved.AccountId, saved.CreatedBy, saved.Amount));
    }

    [Fact]
    public async Task A_movement_may_keep_a_rubro_archived_since_but_not_move_to_one()
    {
        await using var db = await FreshAsync();
        var (ana, fruit, meat) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"), await RubroAsync(db, "Carnes"));
        var (inFruit, _) = await Ledger(db).AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), 85_000m, null, null), ana, Ct);
        var (inMeat, _) = await Ledger(db).AddAsync(Guid.CreateVersion7(), new(meat, new(2026, 12, 15), 40_000m, null, null), ana, Ct);
        await db.Rubros.Where(r => r.Id == fruit).ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, Now), Ct);

        await Ledger(db).UpdateAsync(inFruit.Id, new(fruit, new(2026, 12, 15), 90_000m, null, null), Ct);
        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Ledger(db).UpdateAsync(inMeat.Id, new(fruit, new(2026, 12, 15), 40_000m, null, null), Ct));

        Assert.Equal(90_000m, (await db.Movements.AsNoTracking().SingleAsync(m => m.Id == inFruit.Id, Ct)).Amount);
        Assert.Equal("rubroId", refusal.Field);
    }

    [Fact]
    public async Task Editing_or_deleting_a_movement_that_isnt_there_is_not_found()
    {
        await using var db = await FreshAsync();
        var (ana, fruit) = (await TestData.SavedMemberAsync(db, Ct), await RubroAsync(db, "Frutas"));
        var (added, _) = await Ledger(db).AddAsync(Guid.CreateVersion7(), new(fruit, new(2026, 12, 15), 100m, null, null), ana, Ct);

        await Ledger(db).DeleteAsync(added.Id, Ct);
        await db.Rubros.Where(r => r.Id == fruit).ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, Now), Ct);
        var edit = await Assert.ThrowsAsync<NotFoundException>(() => Ledger(db).UpdateAsync(added.Id, new(fruit, new(2026, 12, 15), 100m, null, null), Ct)); // gone, not "choose a rubro"
        var delete = await Assert.ThrowsAsync<NotFoundException>(() => Ledger(db).DeleteAsync(added.Id, Ct));

        Assert.False(await db.Movements.AnyAsync(Ct));
        Assert.Equal(("No such movement.", "No such movement."), (edit.Message, delete.Message));
    }

    [Fact]
    public async Task Values_are_required_and_a_month_is_its_first_day()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => Ledger(db).AddAsync(Guid.CreateVersion7(), null!, Guid.CreateVersion7(), Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Ledger(db).UpdateAsync(Guid.CreateVersion7(), null!, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Ledger(db).MonthAsync(new DateOnly(2026, 12, 15), Guid.Empty, Ct));
    }

    private MovementLedger Ledger(BudgetDbContext db) => new(db, _time);

    /// <summary>A rubro under its own category and concept ("Comida" › "Mercado").</summary>
    private static async Task<Guid> RubroAsync(BudgetDbContext db, string name, bool archived = false)
    {
        var category = new Category { Name = $"Comida {name}" };
        var concept = new Concept { Category = category, Name = "Mercado" };
        var rubro = new Rubro { Concept = concept, Name = name, ArchivedAt = archived ? Now : null };
        db.Rubros.Add(rubro);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return rubro.Id;
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
