using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

/// <summary>
/// The database itself enforces the rules in docs/data-model.md, so bad data is rejected even if
/// application code has a bug. Each test runs in a transaction that is rolled back.
/// </summary>
public class ConstraintTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_movement_of_zero_is_rejected()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var rubro = TestData.Rubro(db);
        var member = TestData.Member(db);
        db.Movements.Add(new Movement { RubroId = rubro.Id, CreatedBy = member.Id, OccurredOn = new DateOnly(2026, 3, 1), Amount = 0m });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_movements_amount");
    }

    [Fact]
    public async Task Income_must_be_positive()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        db.IncomeEntries.Add(new IncomeEntry { CreatedBy = member.Id, ReceivedOn = new DateOnly(2026, 3, 1), Amount = -1m });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_income_entries_amount");
    }

    [Fact]
    public async Task An_allocation_share_above_100_percent_is_rejected()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var category = new Category { Name = TestData.Unique("Viajes") };
        db.Categories.Add(category);
        db.BudgetAllocations.Add(new BudgetAllocation { Month = new DateOnly(2026, 3, 1), CategoryId = category.Id, Share = 1.5m });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_budget_allocations_share");
    }

    [Fact]
    public async Task An_allocation_month_must_be_the_first_day()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var category = new Category { Name = TestData.Unique("Viajes") };
        db.Categories.Add(category);
        db.BudgetAllocations.Add(new BudgetAllocation { Month = new DateOnly(2026, 3, 15), CategoryId = category.Id, Share = 0.1m });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_budget_allocations_month");
    }

    [Fact]
    public async Task Two_active_categories_cannot_share_a_name()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var name = TestData.Unique("Lujos");
        db.Categories.Add(new Category { Name = name });
        await db.SaveChangesAsync(Ct);
        db.Categories.Add(new Category { Name = name });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_categories_name");
    }

    [Fact]
    public async Task An_archived_name_can_be_reused()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var name = TestData.Unique("Lujos");
        db.Categories.Add(new Category { Name = name, ArchivedAt = DateTimeOffset.UtcNow });
        db.Categories.Add(new Category { Name = name });

        await db.SaveChangesAsync(Ct);

        Assert.Equal(2, await db.Categories.CountAsync(c => c.Name == name, Ct));
    }

    [Fact]
    public async Task Concept_names_are_unique_within_a_category_only()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var first = new Category { Name = TestData.Unique("Gastos") };
        var second = new Category { Name = TestData.Unique("Viajes") };
        db.Concepts.Add(new Concept { Name = "Otros", Category = first });
        db.Concepts.Add(new Concept { Name = "Otros", Category = second });
        await db.SaveChangesAsync(Ct);

        db.Concepts.Add(new Concept { Name = "Otros", Category = first });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_concepts_category_id_name");
    }

    [Fact]
    public async Task Rubro_names_are_unique_within_a_concept()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var rubro = TestData.Rubro(db);
        await db.SaveChangesAsync(Ct);

        db.Rubros.Add(new Rubro { Name = rubro.Name, ConceptId = rubro.ConceptId });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_rubros_concept_id_name");
    }

    [Fact]
    public async Task A_rubro_with_movements_cannot_be_deleted()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var rubro = TestData.Rubro(db);
        var member = TestData.Member(db);
        db.Movements.Add(new Movement { RubroId = rubro.Id, CreatedBy = member.Id, OccurredOn = new DateOnly(2026, 3, 1), Amount = 10_000m });
        await db.SaveChangesAsync(Ct);

        // Forget the loaded movement, as a separate request would, so the database itself must refuse.
        db.ChangeTracker.Clear();
        db.Rubros.Remove(await db.Rubros.SingleAsync(r => r.Id == rubro.Id, Ct));

        await DbAssert.RejectsAsync(db, DbAssert.RestrictViolation, "fk_movements_rubros_rubro_id");
    }

    [Fact]
    public async Task Device_token_hashes_are_unique()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        byte[] hash = [1, 2, 3, 4];
        db.Devices.Add(new Device { Member = member, Name = "Phone", TokenHash = hash });
        db.Devices.Add(new Device { Member = member, Name = "Laptop", TokenHash = [.. hash] });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_devices_token_hash");
    }

    [Fact]
    public async Task Enum_columns_reject_unknown_values_even_from_raw_sql()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO members (id, display_name, role) VALUES ({Guid.CreateVersion7()}, {TestData.Unique("x")}, {"superuser"})", Ct));

        Assert.Equal(DbAssert.CheckViolation, error.SqlState);
        Assert.Equal("ck_members_role", error.ConstraintName);
    }
}
