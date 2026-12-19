using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests;

/// <summary>Made-up data (D12). Names get a unique suffix so parallel tests never collide.</summary>
internal static class TestData
{
    public static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    public static Member Member(BudgetDbContext db)
    {
        var member = new Member { DisplayName = Unique("Test member") };
        db.Members.Add(member);
        return member;
    }

    /// <summary>Adds a category → concept → rubro chain and returns the rubro.</summary>
    public static Rubro Rubro(BudgetDbContext db)
    {
        var category = new Category { Name = Unique("Gastos") };
        var concept = new Concept { Name = "Alimentación", Category = category };
        var rubro = new Rubro { Name = "Supermercado", Concept = concept };
        db.Rubros.Add(rubro);
        return rubro;
    }

    /// <summary>Saves a member and returns their id.</summary>
    public static async Task<Guid> SavedMemberAsync(BudgetDbContext db, CancellationToken cancellationToken, string name = "Ana")
    {
        var member = new Member { DisplayName = name };
        db.Members.Add(member);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return member.Id;
    }

    /// <summary>Saves a top-level category and returns its id.</summary>
    public static async Task<Guid> SavedCategoryAsync(
        BudgetDbContext db, string name, int order, CancellationToken cancellationToken, decimal opening = 0m, bool archived = false, DateTimeOffset createdAt = default)
    {
        var category = new Category { Name = name, SortOrder = order, OpeningBalance = opening, ArchivedAt = archived ? DateTimeOffset.UtcNow : null, CreatedAt = createdAt };
        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return category.Id;
    }

    /// <summary>Saves an income entry (a salary), recorded by the first member, made if there is none.</summary>
    public static async Task SavedIncomeAsync(BudgetDbContext db, DateOnly received, decimal amount, CancellationToken cancellationToken)
    {
        var member = await db.Members.Select(m => (Guid?)m.Id).FirstOrDefaultAsync(cancellationToken) ?? await SavedMemberAsync(db, cancellationToken);
        db.IncomeEntries.Add(new IncomeEntry { Id = Guid.CreateVersion7(), CreatedBy = member, Kind = IncomeKind.Salary, ReceivedOn = received, Amount = amount });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }
}
