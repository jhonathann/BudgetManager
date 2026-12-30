using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Categories;

/// <summary>The tree's rules (D17), each test on a fresh database. Names and amounts are made up.</summary>
public class CategoryTreeTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    // ---- Building and listing

    [Fact]
    public async Task Items_are_listed_in_the_order_they_were_added_with_what_is_under_them()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("  Comida ", 150_000.50m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddConceptAsync(food.Id, "Restaurantes", Ct);
        await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        await tree.AddRubroAsync(market.Id, "Carnes", Ct);

        var listed = await tree.ListAsync(includeArchived: false, Ct);

        Assert.Equal(["Comida", "Hogar"], listed.Select(c => c.Name));
        Assert.Equal((food.Id, 150_000.50m, (DateTimeOffset?)null), (listed[0].Id, listed[0].OpeningBalance, listed[0].ArchivedAt));
        Assert.Equal(["Mercado", "Restaurantes"], listed[0].Concepts.Select(c => c.Name));
        Assert.Equal(["Frutas", "Carnes"], listed[0].Concepts[0].Rubros.Select(r => r.Name));
        Assert.Equal((food.Id, market.Id), (listed[0].Concepts[0].CategoryId, listed[0].Concepts[0].Rubros[0].ConceptId));
        Assert.Equal((home.Id, home.Name, home.OpeningBalance), (listed[1].Id, listed[1].Name, listed[1].OpeningBalance));
        Assert.Empty(listed[1].Concepts);
    }

    [Fact]
    public async Task A_name_is_unique_among_its_active_siblings_ignoring_case()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddRubroAsync(market.Id, "Frutas", Ct);

        var category = await Assert.ThrowsAsync<ConflictException>(() => tree.AddCategoryAsync(new("COMIDA", 0m), Ct));
        var concept = await Assert.ThrowsAsync<ConflictException>(() => tree.AddConceptAsync(food.Id, "mercado", Ct));
        var rubro = await Assert.ThrowsAsync<ConflictException>(() => tree.AddRubroAsync(market.Id, "frutas", Ct));
        await tree.AddConceptAsync(home.Id, "Mercado", Ct); // another category: a different parent
        await tree.AddCategoryAsync(new("Cómida", 0m), Ct);       // accents still count

        Assert.Equal(("There's already a category named 'COMIDA'.", "name"), (category.Message, category.Field));
        Assert.Equal(("This category already has a concept named 'mercado'.", "name"), (concept.Message, concept.Field));
        Assert.Equal(("This concept already has a rubro named 'frutas'.", "name"), (rubro.Message, rubro.Field));
        Assert.False(db.ChangeTracker.HasChanges()); // nothing left tracked from the refused adds
    }

    [Fact]
    public async Task Any_other_failure_to_save_passes_through_and_leaves_nothing_tracked()
    {
        var options = new DbContextOptionsBuilder<BudgetDbContext>(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()))
            .AddInterceptors(new FailSaves());
        await using var db = new BudgetDbContext(options.Options);

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => Tree(db).AddCategoryAsync(new("Comida", 0m), Ct));

        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task An_archived_name_can_be_used_again()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var old = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        await tree.ArchiveCategoryAsync(old.Id, Ct);

        var again = await tree.AddCategoryAsync(new("viajes", 0m), Ct);

        Assert.Equal(["viajes"], (await tree.ListAsync(false, Ct)).Select(c => c.Name));
        Assert.NotEqual(old.Id, again.Id);
    }

    [Fact]
    public async Task Names_and_amounts_follow_the_shared_rules()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);

        Assert.Equal("name", (await Assert.ThrowsAsync<InvalidValueException>(() => tree.AddCategoryAsync(new(" ", 0m), Ct))).Field);
        Assert.Equal("openingBalance", (await Assert.ThrowsAsync<InvalidValueException>(() => tree.AddCategoryAsync(new("Hogar", 0.001m), Ct))).Field);
        Assert.Equal("name", (await Assert.ThrowsAsync<InvalidValueException>(() => tree.AddConceptAsync(food.Id, null, Ct))).Field);
        Assert.Equal("name", (await Assert.ThrowsAsync<InvalidValueException>(() => tree.AddRubroAsync(market.Id, new string('a', 101), Ct))).Field);
        Assert.Equal("openingBalance", (await Assert.ThrowsAsync<InvalidValueException>(() => tree.UpdateCategoryAsync(food.Id, new("Comida", 1e12m), Ct))).Field);
        Assert.Equal("name", (await Assert.ThrowsAsync<InvalidValueException>(() => tree.UpdateConceptAsync(market.Id, "", food.Id, Ct))).Field);
    }

    [Fact]
    public async Task Adding_under_an_unknown_or_archived_parent_is_refused()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.ArchiveCategoryAsync(food.Id, Ct);

        var unknownCategory = await Assert.ThrowsAsync<NotFoundException>(() => tree.AddConceptAsync(Guid.CreateVersion7(), "Mercado", Ct));
        var unknownConcept = await Assert.ThrowsAsync<NotFoundException>(() => tree.AddRubroAsync(Guid.CreateVersion7(), "Frutas", Ct));
        var archivedCategory = await Assert.ThrowsAsync<ConflictException>(() => tree.AddConceptAsync(food.Id, "Otro", Ct));
        var archivedConcept = await Assert.ThrowsAsync<ConflictException>(() => tree.AddRubroAsync(market.Id, "Frutas", Ct));

        Assert.Equal(("No such category.", "No such concept."), (unknownCategory.Message, unknownConcept.Message));
        Assert.Equal("That category is archived: restore it first.", archivedCategory.Message);
        Assert.Equal("That concept is archived: restore it first.", archivedConcept.Message);
    }

    // ---- Editing

    [Fact]
    public async Task A_category_is_renamed_and_its_opening_balance_set()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        await tree.AddCategoryAsync(new("Hogar", 0m), Ct);

        Assert.True(await tree.UpdateCategoryAsync(food.Id, new(" Alimentación ", -20_000m), Ct));
        Assert.False(await tree.UpdateCategoryAsync(food.Id, new("alimentación", -20_000m), Ct)); // only the case changes: still its own name, same balance
        var taken = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateCategoryAsync(food.Id, new("HOGAR", 0m), Ct));

        var listed = (await tree.ListAsync(false, Ct))[0];
        Assert.Equal(("alimentación", -20_000m), (listed.Name, listed.OpeningBalance));
        Assert.Equal(("There's already a category named 'HOGAR'.", "name"), (taken.Message, taken.Field));
    }

    // ---- Colour and savings (#91)

    [Fact]
    public async Task A_new_category_takes_the_first_colour_no_active_category_has_unless_one_is_given()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        await tree.ArchiveCategoryAsync(food.Id, Ct); // its colour is free again
        var travel = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        var savings = await tree.AddCategoryAsync(new("Ahorros", 0m, Color: "#b69cff", Kind: CategoryKind.Savings), Ct);

        Assert.Equal(("#5BD46A", "#8FA3B8", "#5BD46A"), (food.Color, home.Color, travel.Color));
        Assert.Equal(("#B69CFF", CategoryKind.Savings), (savings.Color, savings.Kind));
        Assert.Equal(CategoryKind.Spending, travel.Kind); // left out: «Del mes»
        var listed = await tree.ListAsync(includeArchived: true, Ct);
        Assert.Equal(["#5BD46A", "#8FA3B8", "#5BD46A", "#B69CFF"], listed.Select(c => c.Color)); // as kept
        Assert.Equal([CategoryKind.Spending, CategoryKind.Spending, CategoryKind.Spending, CategoryKind.Savings], listed.Select(c => c.Kind));
    }

    [Fact]
    public async Task An_edit_sets_the_colour_and_kind_when_given_and_keeps_them_otherwise()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);

        await tree.UpdateCategoryAsync(food.Id, new("Comida", 0m, Color: "#FF7FA8", Kind: CategoryKind.Fund), Ct);
        var changed = (await tree.ListAsync(includeArchived: false, Ct)).Single();
        await tree.UpdateCategoryAsync(food.Id, new("Alimentación", 10m), Ct); // an app that doesn't send them
        var kept = (await tree.ListAsync(includeArchived: false, Ct)).Single();

        Assert.Equal(("#FF7FA8", CategoryKind.Fund), (changed.Color, changed.Kind));
        Assert.Equal(("Alimentación", "#FF7FA8", CategoryKind.Fund), (kept.Name, kept.Color, kept.Kind));
    }

    [Fact]
    public async Task A_colour_outside_the_palette_is_refused_at_its_field_and_nothing_changes()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);

        var adding = await Assert.ThrowsAsync<InvalidValueException>(() => tree.AddCategoryAsync(new("Hogar", 0m, Color: "#000000"), Ct));
        var editing = await Assert.ThrowsAsync<InvalidValueException>(() => tree.UpdateCategoryAsync(food.Id, new("Otra", 0m, Color: "rojo"), Ct));

        Assert.Equal(("color", "color"), (adding.Field, editing.Field));
        var listed = await tree.ListAsync(includeArchived: false, Ct);
        Assert.Equal([("Comida", "#5BD46A")], listed.Select(c => (c.Name, c.Color)));
    }

    [Fact]
    public async Task Only_known_and_active_items_are_edited()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var fruit = await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var other = await tree.AddConceptAsync(home.Id, "Aseo", Ct);
        await tree.ArchiveCategoryAsync(food.Id, Ct);

        Assert.Equal("No such category.", (await Assert.ThrowsAsync<NotFoundException>(() => tree.UpdateCategoryAsync(Guid.CreateVersion7(), new("X", 0m), Ct))).Message);
        Assert.Equal("No such concept.", (await Assert.ThrowsAsync<NotFoundException>(() => tree.UpdateConceptAsync(Guid.CreateVersion7(), "X", home.Id, Ct))).Message);
        Assert.Equal("No such rubro.", (await Assert.ThrowsAsync<NotFoundException>(() => tree.UpdateRubroAsync(Guid.CreateVersion7(), "X", other.Id, fedAccountId: null, Ct))).Message);
        Assert.Equal("That category is archived: restore it first.", (await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateCategoryAsync(food.Id, new("X", 0m), Ct))).Message);
        Assert.Equal("That concept is archived: restore it first.", (await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateConceptAsync(market.Id, "X", home.Id, Ct))).Message);
        Assert.Equal("That rubro is archived: restore it first.", (await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(fruit.Id, "X", other.Id, fedAccountId: null, Ct))).Message);
    }

    [Fact]
    public async Task Moving_a_concept_puts_it_last_under_its_new_category_with_its_rubros()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddRubroAsync(market.Id, "Aseo", Ct);
        await tree.AddConceptAsync(home.Id, "Servicios", Ct);
        await tree.AddConceptAsync(home.Id, "Agua", Ct); // a name that sorts first: last means last, not a tie

        await tree.UpdateConceptAsync(market.Id, "Supermercado", home.Id, Ct);

        var listed = await tree.ListAsync(false, Ct);
        Assert.Empty(listed[0].Concepts);
        Assert.Equal(["Servicios", "Agua", "Supermercado"], listed[1].Concepts.Select(c => c.Name));
        Assert.Equal(["Aseo"], listed[1].Concepts[2].Rubros.Select(r => r.Name));
    }

    [Fact]
    public async Task Renaming_in_place_keeps_the_position()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddConceptAsync(food.Id, "Restaurantes", Ct);
        var fruit = await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        await tree.AddRubroAsync(market.Id, "Carnes", Ct);

        await tree.UpdateConceptAsync(market.Id, "Supermercado", food.Id, Ct);
        await tree.UpdateRubroAsync(fruit.Id, "Frutas y verduras", market.Id, fedAccountId: null, Ct);

        var concepts = (await tree.ListAsync(false, Ct))[0].Concepts;
        Assert.Equal(["Supermercado", "Restaurantes"], concepts.Select(c => c.Name));
        Assert.Equal(["Frutas y verduras", "Carnes"], concepts[0].Rubros.Select(r => r.Name));
    }

    // ---- A savings rubro feeds an account (D35, #181)

    [Fact]
    public async Task A_savings_rubro_feeds_an_active_followed_account_and_a_missing_one_clears_it()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);

        await tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);

        Assert.Equal(fund, Rubro(await tree.ListAsync(false, Ct)).FedAccountId);
        await tree.UpdateRubroAsync(monthly.Id, "Aporte", funds.Id, fedAccountId: null, Ct);
        Assert.Null(Rubro(await tree.ListAsync(false, Ct)).FedAccountId);
    }

    [Fact]
    public async Task Only_a_savings_rubro_feeds_an_account_and_only_an_active_followed_one()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var fruit = await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);
        var bank = await TestData.SavedAccountAsync(db, "Banco", Domain.Accounts.AccountKind.Bank, Ct); // not followed
        var closed = await TestData.SavedAccountAsync(db, "Cerrado", Domain.Accounts.AccountKind.Investment, Ct, followed: true, archived: true);

        var notSavings = await Assert.ThrowsAsync<InvalidValueException>(() => tree.UpdateRubroAsync(fruit.Id, "Frutas", market.Id, fund, Ct));
        var notFollowed = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, bank, Ct));
        var archived = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, closed, Ct));
        var unknown = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, Guid.CreateVersion7(), Ct));

        Assert.Equal(["fedAccountId"], new[] { notSavings.Field, notFollowed.Field, archived.Field, unknown.Field }.Distinct());
        Assert.Null(Rubro(await tree.ListAsync(false, Ct), "Aporte mensual").FedAccountId);
    }

    [Fact]
    public async Task A_rubro_keeps_the_account_it_feeds_after_it_stops_being_followed()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);
        await tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);
        await db.Accounts.Where(a => a.Id == fund).ExecuteUpdateAsync(set => set.SetProperty(a => a.FollowsReturn, false), Ct);

        await tree.UpdateRubroAsync(monthly.Id, "Aporte", funds.Id, fund, Ct); // a rename keeps it

        Assert.Equal(fund, Rubro(await tree.ListAsync(false, Ct)).FedAccountId);
    }

    [Fact]
    public async Task A_category_that_stops_being_savings_and_a_concept_moved_out_of_one_leave_their_rubros_feeding_none()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var pensions = await tree.AddConceptAsync(savings.Id, "Pensiones", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var voluntary = await tree.AddRubroAsync(pensions.Id, "Voluntaria", Ct);
        var spending = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);
        await tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);
        await tree.UpdateRubroAsync(voluntary.Id, "Voluntaria", pensions.Id, fund, Ct);

        await tree.UpdateConceptAsync(pensions.Id, "Pensiones", spending.Id, Ct); // moved out: its rubro feeds none
        Assert.Equal((fund, (Guid?)null), (Rubro(await tree.ListAsync(false, Ct), "Aporte mensual").FedAccountId, Rubro(await tree.ListAsync(false, Ct), "Voluntaria").FedAccountId));
        await tree.UpdateCategoryAsync(savings.Id, new("Ahorro", 0m), Ct); // no kind sent: still savings
        Assert.Equal(fund, Rubro(await tree.ListAsync(false, Ct), "Aporte mensual").FedAccountId);
        await tree.UpdateConceptAsync(funds.Id, "Fondos", savings.Id, Ct); // renamed in place: still savings
        Assert.Equal(fund, Rubro(await tree.ListAsync(false, Ct), "Aporte mensual").FedAccountId);
        await tree.UpdateCategoryAsync(savings.Id, new("Ahorro", 0m, Kind: CategoryKind.Fund), Ct);

        Assert.Null(Rubro(await tree.ListAsync(false, Ct), "Aporte mensual").FedAccountId);
    }

    [Fact]
    public async Task A_linked_rubro_moved_out_of_savings_keeping_its_account_is_refused()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);
        await tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);

        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => tree.UpdateRubroAsync(monthly.Id, "Aporte mensual", market.Id, fund, Ct)); // the link as it was: still refused

        Assert.Equal("fedAccountId", refusal.Field);
    }

    [Fact]
    public async Task Linking_to_an_account_being_archived_waits_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);

        await using var archiving = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archive = await archiving.Database.BeginTransactionAsync(Ct);
        await archiving.Database.ExecuteSqlAsync($"UPDATE accounts SET archived_at = now() WHERE id = {fund}", Ct);

        await using var linkingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var link = Tree(linkingDb).UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FROM accounts", Ct);
        await archive.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => link);
    }

    [Fact]
    public async Task Linking_under_a_category_whose_kind_is_changing_waits_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);

        await using var changing = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var change = await changing.Database.BeginTransactionAsync(Ct);
        await changing.Database.ExecuteSqlAsync($"UPDATE categories SET kind = 'fund' WHERE id = {savings.Id}", Ct);

        await using var linkingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var link = Tree(linkingDb).UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FROM categories", Ct);
        await change.CommitAsync(Ct);

        Assert.Equal("fedAccountId", (await Assert.ThrowsAsync<InvalidValueException>(() => link)).Field); // no longer savings once it can read it
    }

    [Fact]
    public async Task Linking_under_a_concept_moving_to_another_category_waits_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var other = await tree.AddCategoryAsync(new("Otro ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);

        await using var moving = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var move = await moving.Database.BeginTransactionAsync(Ct);
        await moving.Database.ExecuteSqlAsync($"UPDATE concepts SET category_id = {other.Id} WHERE id = {funds.Id}", Ct);

        await using var linkingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var link = Tree(linkingDb).UpdateRubroAsync(monthly.Id, "Aporte mensual", funds.Id, fund, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FROM concepts", Ct);
        await move.CommitAsync(Ct);

        Assert.Equal("conceptId", (await Assert.ThrowsAsync<ConflictException>(() => link)).Field); // its category, held, isn't the concept's any more
    }

    [Fact]
    public async Task The_accounts_a_rubro_can_feed_are_the_active_followed_ones_and_the_one_it_feeds()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var savings = await tree.AddCategoryAsync(new("Ahorro", 0m, Kind: CategoryKind.Savings), Ct);
        var funds = await tree.AddConceptAsync(savings.Id, "Fondos", Ct);
        var monthly = await tree.AddRubroAsync(funds.Id, "Aporte mensual", Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", Domain.Accounts.AccountKind.Investment, Ct, followed: true);
        var bank = await TestData.SavedAccountAsync(db, "Banco", Domain.Accounts.AccountKind.Bank, Ct);
        await TestData.SavedAccountAsync(db, "Cerrado", Domain.Accounts.AccountKind.Investment, Ct, followed: true, archived: true);
        await TestData.SavedAccountAsync(db, "Aaa pensión", Domain.Accounts.AccountKind.Pension, Ct, followed: true);
        await db.Rubros.Where(r => r.Id == monthly.Id).ExecuteUpdateAsync(set => set.SetProperty(r => r.FedAccountId, bank), Ct); // linked before it stopped being followed

        var feedable = await tree.FeedableAccountsAsync(monthly.Id, Ct);

        Assert.Equal(["Aaa pensión", "Banco", "Fondo"], feedable.Accounts.Select(a => a.Name)); // by name
        Assert.Equal(bank, feedable.FedAccountId);
        Assert.Contains(feedable.Accounts, a => a.Id == fund);
        var unlinked = await tree.AddRubroAsync(funds.Id, "Extra", Ct);
        Assert.Equal(["Aaa pensión", "Fondo"], (await tree.FeedableAccountsAsync(unlinked.Id, Ct)).Accounts.Select(a => a.Name)); // feeding none: only the ones it can
        await Assert.ThrowsAsync<NotFoundException>(() => tree.FeedableAccountsAsync(Guid.CreateVersion7(), Ct));
    }

    private static RubroResponse Rubro(IReadOnlyList<CategoryResponse> tree, string? name = null) =>
        tree.SelectMany(c => c.Concepts).SelectMany(c => c.Rubros).Single(r => name is null || r.Name == name); // the only one, or this one

    [Fact]
    public async Task Moving_a_rubro_puts_it_last_under_its_new_concept()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var outside = await tree.AddConceptAsync(food.Id, "Restaurantes", Ct);
        var snacks = await tree.AddRubroAsync(market.Id, "Onces", Ct);
        await tree.AddRubroAsync(outside.Id, "Almuerzos", Ct);
        await tree.AddRubroAsync(outside.Id, "Cenas", Ct);

        await tree.UpdateRubroAsync(snacks.Id, "Onces", outside.Id, fedAccountId: null, Ct);

        var concepts = (await tree.ListAsync(false, Ct))[0].Concepts;
        Assert.Empty(concepts[0].Rubros);
        Assert.Equal(["Almuerzos", "Cenas", "Onces"], concepts[1].Rubros.Select(r => r.Name));
    }

    [Fact]
    public async Task Moving_into_an_archived_or_unknown_parent_or_onto_a_taken_name_is_refused()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var travel = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var hotels = await tree.AddConceptAsync(travel.Id, "Hoteles", Ct);
        await tree.AddConceptAsync(home.Id, "mercado", Ct);
        var fruit = await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        var cleaning = await tree.AddConceptAsync(home.Id, "Aseo", Ct);
        await tree.AddRubroAsync(cleaning.Id, "FRUTAS", Ct);
        await tree.ArchiveCategoryAsync(travel.Id, Ct);

        var archivedCategory = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateConceptAsync(market.Id, "Mercado", travel.Id, Ct));
        var archivedConcept = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(fruit.Id, "Frutas", hotels.Id, fedAccountId: null, Ct));
        var unknownCategory = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateConceptAsync(market.Id, "Mercado", Guid.CreateVersion7(), Ct));
        var unknownConcept = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(fruit.Id, "Frutas", Guid.CreateVersion7(), fedAccountId: null, Ct));
        var conceptTaken = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateConceptAsync(market.Id, "Mercado", home.Id, Ct));
        var rubroTaken = await Assert.ThrowsAsync<ConflictException>(() => tree.UpdateRubroAsync(fruit.Id, "Frutas", cleaning.Id, fedAccountId: null, Ct));

        // The target the form picked is the problem: a conflict at that field, not "this item is gone" (404).
        Assert.Equal(("That category is archived: restore it first.", "categoryId"), (archivedCategory.Message, archivedCategory.Field));
        Assert.Equal(("That concept is archived: restore it first.", "conceptId"), (archivedConcept.Message, archivedConcept.Field));
        Assert.Equal(("There's no such category to move it to.", "categoryId"), (unknownCategory.Message, unknownCategory.Field));
        Assert.Equal(("There's no such concept to move it to.", "conceptId"), (unknownConcept.Message, unknownConcept.Field));
        Assert.Equal(("That category already has a concept named 'Mercado'.", "name"), (conceptTaken.Message, conceptTaken.Field));
        Assert.Equal(("That concept already has a rubro named 'Frutas'.", "name"), (rubroTaken.Message, rubroTaken.Field));
        Assert.Equal(food.Id, (await db.Concepts.AsNoTracking().SingleAsync(c => c.Id == market.Id, Ct)).CategoryId); // nothing moved
    }

    // ---- Ordering

    [Fact]
    public async Task Each_level_takes_a_new_order()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var outside = await tree.AddConceptAsync(food.Id, "Restaurantes", Ct);
        var fruit = await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        var meat = await tree.AddRubroAsync(market.Id, "Carnes", Ct);

        await tree.ReorderCategoriesAsync([home.Id, food.Id], Ct);
        await tree.ReorderConceptsAsync(food.Id, [outside.Id, market.Id], Ct);
        await tree.ReorderRubrosAsync(market.Id, [meat.Id, fruit.Id], Ct);

        var listed = await tree.ListAsync(false, Ct);
        Assert.Equal(["Hogar", "Comida"], listed.Select(c => c.Name));
        Assert.Equal(["Restaurantes", "Mercado"], listed[1].Concepts.Select(c => c.Name));
        Assert.Equal(["Carnes", "Frutas"], listed[1].Concepts[1].Rubros.Select(r => r.Name));
    }

    [Fact]
    public async Task An_order_that_misses_an_item_or_names_a_parent_that_isnt_there_is_refused()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var archived = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        await tree.ArchiveCategoryAsync(archived.Id, Ct);

        await Assert.ThrowsAsync<ConflictException>(() => tree.ReorderCategoriesAsync([home.Id], Ct));
        await Assert.ThrowsAsync<ConflictException>(() => tree.ReorderCategoriesAsync([home.Id, food.Id, archived.Id], Ct)); // archived isn't listed
        await Assert.ThrowsAsync<NotFoundException>(() => tree.ReorderConceptsAsync(Guid.CreateVersion7(), [], Ct));
        await Assert.ThrowsAsync<ConflictException>(() => tree.ReorderConceptsAsync(archived.Id, [], Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => tree.ReorderRubrosAsync(Guid.CreateVersion7(), [], Ct));
        await tree.ReorderRubrosAsync(market.Id, [], Ct); // no rubros yet: the empty order is the whole list

        Assert.Equal(["Comida", "Hogar"], (await tree.ListAsync(false, Ct)).Select(c => c.Name)); // unchanged
    }

    // ---- Archiving and restoring

    [Fact]
    public async Task Archiving_a_category_archives_everything_under_it_at_once()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 80_000m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        await tree.AddCategoryAsync(new("Hogar", 0m), Ct);

        Assert.True(await tree.ArchiveCategoryAsync(food.Id, Ct));
        Assert.False(await tree.ArchiveCategoryAsync(food.Id, Ct)); // again: nothing changes

        Assert.Equal(["Hogar"], (await tree.ListAsync(false, Ct)).Select(c => c.Name));
        var archived = (await tree.ListAsync(includeArchived: true, Ct))[0];
        Assert.Equal((Now, 80_000m), (archived.ArchivedAt, archived.OpeningBalance)); // the balance stays
        Assert.Equal(Now, archived.Concepts[0].ArchivedAt);
        Assert.Equal(Now, archived.Concepts[0].Rubros[0].ArchivedAt);
    }

    [Fact]
    public async Task Archiving_a_concept_archives_its_rubros_and_a_rubro_only_itself()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var outside = await tree.AddConceptAsync(food.Id, "Restaurantes", Ct);
        await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        var lunch = await tree.AddRubroAsync(outside.Id, "Almuerzos", Ct);
        await tree.AddRubroAsync(outside.Id, "Cenas", Ct);

        bool[] changed =
        [
            await tree.ArchiveConceptAsync(market.Id, Ct), await tree.ArchiveConceptAsync(market.Id, Ct),
            await tree.ArchiveRubroAsync(lunch.Id, Ct), await tree.ArchiveRubroAsync(lunch.Id, Ct),
        ];
        Assert.Equal([true, false, true, false], changed); // the second time, nothing changes

        var concepts = (await tree.ListAsync(false, Ct))[0].Concepts;
        Assert.Equal(["Restaurantes"], concepts.Select(c => c.Name));
        Assert.Equal(["Cenas"], concepts[0].Rubros.Select(r => r.Name));
        Assert.Equal(Now, (await db.Rubros.AsNoTracking().SingleAsync(r => r.Name == "Frutas", Ct)).ArchivedAt);
    }

    [Fact]
    public async Task Archiving_or_restoring_something_unknown_is_refused()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var unknown = Guid.CreateVersion7();

        Func<Task>[] actions =
        [
            () => tree.ArchiveCategoryAsync(unknown, Ct), () => tree.ArchiveConceptAsync(unknown, Ct), () => tree.ArchiveRubroAsync(unknown, Ct),
            () => tree.RestoreCategoryAsync(unknown, Ct), () => tree.RestoreConceptAsync(unknown, Ct), () => tree.RestoreRubroAsync(unknown, Ct),
        ];

        foreach (var action in actions)
        {
            await Assert.ThrowsAsync<NotFoundException>(action);
        }
    }

    [Fact]
    public async Task Restoring_brings_back_what_was_archived_with_it_last_in_its_list()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var travel = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        await tree.AddCategoryAsync(new("Hogar", 0m), Ct);
        var hotels = await tree.AddConceptAsync(travel.Id, "Hoteles", Ct);
        var flights = await tree.AddConceptAsync(travel.Id, "Vuelos", Ct);
        await tree.AddRubroAsync(hotels.Id, "Nacionales", Ct);
        var abroad = await tree.AddRubroAsync(hotels.Id, "Internacionales", Ct);
        await tree.ArchiveConceptAsync(flights.Id, Ct);   // on its own, earlier
        _time.Advance(TimeSpan.FromMinutes(1));
        await tree.ArchiveRubroAsync(abroad.Id, Ct);      // on its own, earlier
        _time.Advance(TimeSpan.FromMinutes(1));
        await tree.ArchiveCategoryAsync(travel.Id, Ct);

        Assert.True(await tree.RestoreCategoryAsync(travel.Id, Ct));
        Assert.False(await tree.RestoreCategoryAsync(travel.Id, Ct)); // active already: nothing changes

        var listed = await tree.ListAsync(false, Ct);
        Assert.Equal(["Hogar", "Viajes"], listed.Select(c => c.Name)); // last
        Assert.Equal(["Hoteles"], listed[1].Concepts.Select(c => c.Name));
        Assert.Equal(["Nacionales"], listed[1].Concepts[0].Rubros.Select(r => r.Name));
    }

    [Fact]
    public async Task A_concept_or_rubro_is_restored_only_under_an_active_parent()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var food = await tree.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await tree.AddConceptAsync(food.Id, "Mercado", Ct);
        var outside = await tree.AddConceptAsync(food.Id, "Restaurantes", Ct);
        var fruit = await tree.AddRubroAsync(market.Id, "Frutas", Ct);
        var lunch = await tree.AddRubroAsync(outside.Id, "Almuerzos", Ct);
        await tree.AddRubroAsync(outside.Id, "Cenas", Ct);
        await tree.ArchiveConceptAsync(market.Id, Ct);
        await tree.ArchiveRubroAsync(lunch.Id, Ct);

        var underArchivedConcept = await Assert.ThrowsAsync<ConflictException>(() => tree.RestoreRubroAsync(fruit.Id, Ct));
        bool[] changed =
        [
            await tree.RestoreConceptAsync(market.Id, Ct), await tree.RestoreConceptAsync(market.Id, Ct),
            await tree.RestoreRubroAsync(lunch.Id, Ct), await tree.RestoreRubroAsync(lunch.Id, Ct),
        ];
        Assert.Equal([true, false, true, false], changed);
        await tree.ArchiveCategoryAsync(food.Id, Ct);
        var underArchivedCategory = await Assert.ThrowsAsync<ConflictException>(() => tree.RestoreConceptAsync(market.Id, Ct));

        Assert.Equal("That concept is archived: restore it first.", underArchivedConcept.Message);
        Assert.Equal("That category is archived: restore it first.", underArchivedCategory.Message);
        await tree.RestoreCategoryAsync(food.Id, Ct);
        var concepts = (await tree.ListAsync(false, Ct))[0].Concepts;
        Assert.Equal(["Restaurantes", "Mercado"], concepts.Select(c => c.Name)); // the restored concept went last
        Assert.Equal(["Cenas", "Almuerzos"], concepts[0].Rubros.Select(r => r.Name));
        Assert.Equal(["Frutas"], concepts[1].Rubros.Select(r => r.Name));
    }

    [Fact]
    public async Task Restoring_onto_a_name_taken_meanwhile_is_refused()
    {
        await using var db = await FreshAsync();
        var tree = Tree(db);
        var travel = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        var hotels = await tree.AddConceptAsync(travel.Id, "Hoteles", Ct);
        var abroad = await tree.AddRubroAsync(hotels.Id, "Internacionales", Ct);
        var oldConcept = await tree.AddConceptAsync(travel.Id, "Vuelos", Ct);
        await tree.ArchiveRubroAsync(abroad.Id, Ct);
        await tree.ArchiveConceptAsync(oldConcept.Id, Ct);
        await tree.AddRubroAsync(hotels.Id, "internacionales", Ct);
        await tree.AddConceptAsync(travel.Id, "VUELOS", Ct);
        _time.Advance(TimeSpan.FromMinutes(1)); // archived later, on its own
        await tree.ArchiveCategoryAsync(travel.Id, Ct);
        await tree.AddCategoryAsync(new("viajes", 0m), Ct);

        var category = await Assert.ThrowsAsync<ConflictException>(() => tree.RestoreCategoryAsync(travel.Id, Ct));

        Assert.Equal(("There's already an active category named 'Viajes': rename one of them first.", (string?)null), (category.Message, category.Field));
        await tree.UpdateCategoryAsync((await tree.ListAsync(false, Ct))[0].Id, new("Viajes nuevos", 0m), Ct);
        await tree.RestoreCategoryAsync(travel.Id, Ct);
        var concept = await Assert.ThrowsAsync<ConflictException>(() => tree.RestoreConceptAsync(oldConcept.Id, Ct));
        var rubro = await Assert.ThrowsAsync<ConflictException>(() => tree.RestoreRubroAsync(abroad.Id, Ct));
        Assert.Equal("Its category already has an active concept named 'Vuelos': rename one of them first.", concept.Message);
        Assert.Equal("Its concept already has an active rubro named 'Internacionales': rename one of them first.", rubro.Message);
    }

    // ---- At the same moment

    [Fact]
    public async Task Archiving_a_category_waits_for_a_concept_being_added_and_archives_it_too()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var food = await Tree(db).AddCategoryAsync(new("Comida", 0m), Ct);

        // An add in progress: it holds the category (as HoldCategoryAsync does) and has inserted its concept.
        await using var adding = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var addition = await adding.Database.BeginTransactionAsync(Ct);
        await adding.Database.ExecuteSqlAsync($"SELECT 1 FROM categories WHERE id = {food.Id} AND archived_at IS NULL FOR SHARE", Ct);
        await adding.Database.ExecuteSqlAsync($"INSERT INTO concepts (id, category_id, name, sort_order) VALUES ({Guid.CreateVersion7()}, {food.Id}, 'Mercado', 0)", Ct);

        await using var archivingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var archive = Tree(archivingDb).ArchiveCategoryAsync(food.Id, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "UPDATE categories", Ct);
        await addition.CommitAsync(Ct);
        await archive;

        Assert.Equal(Now, (await db.Concepts.AsNoTracking().SingleAsync(Ct)).ArchivedAt);
    }

    [Fact]
    public async Task Adding_under_a_category_being_archived_waits_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var food = await Tree(db).AddCategoryAsync(new("Comida", 0m), Ct);

        await using var archiving = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archive = await archiving.Database.BeginTransactionAsync(Ct);
        await archiving.Database.ExecuteSqlAsync($"UPDATE categories SET archived_at = now() WHERE id = {food.Id}", Ct);

        await using var addingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var add = Tree(addingDb).AddConceptAsync(food.Id, "Mercado", Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR SHARE", Ct);
        await archive.CommitAsync(Ct);

        Assert.Equal("That category is archived: restore it first.", (await Assert.ThrowsAsync<ConflictException>(() => add)).Message);
        Assert.False(await db.Concepts.AnyAsync(Ct));
    }

    public static TheoryData<string> RacingChanges => ["restore a concept", "move a concept in", "rename a rubro"];

    [Theory]
    [MemberData(nameof(RacingChanges))]
    public async Task A_change_that_needs_a_parent_being_archived_waits_and_is_refused(string change)
    {
        // The archive holds the parent (its row update); the change waits on its shared hold of that parent, then
        // sees it archived. Without the hold, a rename could leave an active rubro under an archived concept.
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var setup = Tree(db);
        var food = await setup.AddCategoryAsync(new("Comida", 0m), Ct);
        var home = await setup.AddCategoryAsync(new("Hogar", 0m), Ct);
        var market = await setup.AddConceptAsync(food.Id, "Mercado", Ct);
        var cleaning = await setup.AddConceptAsync(home.Id, "Aseo", Ct);
        var fruit = await setup.AddRubroAsync(market.Id, "Frutas", Ct);
        await setup.ArchiveConceptAsync(market.Id, Ct);
        await setup.RestoreConceptAsync(market.Id, Ct);
        var archivedConcept = await setup.AddConceptAsync(food.Id, "Restaurantes", Ct);
        await setup.ArchiveConceptAsync(archivedConcept.Id, Ct);
        await using var archiving = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archive = await archiving.Database.BeginTransactionAsync(Ct);
        if (change == "rename a rubro")
        {
            await archiving.Database.ExecuteSqlAsync($"UPDATE concepts SET archived_at = now() WHERE id = {market.Id}", Ct);
        }
        else
        {
            await archiving.Database.ExecuteSqlAsync($"UPDATE categories SET archived_at = now() WHERE id = {food.Id}", Ct);
        }

        await using var changingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var changing = Tree(changingDb);
        Task attempt = change switch
        {
            "restore a concept" => changing.RestoreConceptAsync(archivedConcept.Id, Ct),
            "move a concept in" => changing.UpdateConceptAsync(cleaning.Id, "Aseo", food.Id, Ct),
            _ => changing.UpdateRubroAsync(fruit.Id, "Frutas y verduras", market.Id, fedAccountId: null, Ct),
        };
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR SHARE", Ct);
        await archive.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => attempt);
        Assert.Equal("Frutas", (await db.Rubros.AsNoTracking().SingleAsync(r => r.Id == fruit.Id, Ct)).Name);
        Assert.Equal(home.Id, (await db.Concepts.AsNoTracking().SingleAsync(c => c.Id == cleaning.Id, Ct)).CategoryId);
        Assert.NotNull((await db.Concepts.AsNoTracking().SingleAsync(c => c.Id == archivedConcept.Id, Ct)).ArchivedAt);
    }

    [Theory]
    [InlineData("category")]
    [InlineData("concept")]
    [InlineData("rubro")]
    public async Task Of_two_restores_at_once_only_the_first_changes_anything(string level)
    {
        // Two admins (or a retry) restore the same item: the second waits for the first, then finds nothing left to
        // restore, and says so (no second audit line).
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var setup = Tree(db);
        var food = await setup.AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await setup.AddConceptAsync(food.Id, "Mercado", Ct);
        var fruit = await setup.AddRubroAsync(market.Id, "Frutas", Ct);
        _ = level switch
        {
            "category" => await setup.ArchiveCategoryAsync(food.Id, Ct),
            "concept" => await setup.ArchiveConceptAsync(market.Id, Ct),
            _ => await setup.ArchiveRubroAsync(fruit.Id, Ct),
        };

        await using var first = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var firstRestore = await first.Database.BeginTransactionAsync(Ct);
        _ = level switch
        {
            "category" => await first.Database.ExecuteSqlAsync($"UPDATE categories SET archived_at = NULL WHERE id = {food.Id}", Ct),
            "concept" => await first.Database.ExecuteSqlAsync($"UPDATE concepts SET archived_at = NULL WHERE id = {market.Id}", Ct),
            _ => await first.Database.ExecuteSqlAsync($"UPDATE rubros SET archived_at = NULL WHERE id = {fruit.Id}", Ct),
        };

        await using var secondDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var second = level switch
        {
            "category" => Tree(secondDb).RestoreCategoryAsync(food.Id, Ct),
            "concept" => Tree(secondDb).RestoreConceptAsync(market.Id, Ct),
            _ => Tree(secondDb).RestoreRubroAsync(fruit.Id, Ct),
        };
        await PostgresFixture.WaitUntilBlockedAsync(database, "UPDATE", Ct);
        await firstRestore.CommitAsync(Ct);

        Assert.False(await second);
    }

    [Fact]
    public async Task A_reorder_that_meets_a_sibling_being_archived_waits_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var food = await Tree(db).AddCategoryAsync(new("Comida", 0m), Ct);
        var market = await Tree(db).AddConceptAsync(food.Id, "Mercado", Ct);
        var outside = await Tree(db).AddConceptAsync(food.Id, "Restaurantes", Ct);

        await using var archiving = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var archive = await archiving.Database.BeginTransactionAsync(Ct);
        await archiving.Database.ExecuteSqlAsync($"UPDATE concepts SET archived_at = now() WHERE id = {market.Id}", Ct);

        await using var reorderingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var reorder = Tree(reorderingDb).ReorderConceptsAsync(food.Id, [outside.Id, market.Id], Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR NO KEY UPDATE", Ct);
        await archive.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => reorder); // the list changed: the screen reloads
    }

    private CategoryTree Tree(BudgetDbContext db) => new(db, _time);

    /// <summary>Makes every save fail for a reason that isn't a name already taken.</summary>
    private sealed class FailSaves : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Simulated failure.", new InvalidOperationException("Not a name clash."));
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
