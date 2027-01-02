using Microsoft.EntityFrameworkCore;
using Teddy.Contracts.Wealth;
using Teddy.Domain.Accounts;
using Teddy.Domain.Budgeting;
using Teddy.Domain.Categories;
using Teddy.Domain.Members;
using Teddy.Domain.Movements;
using Teddy.Infrastructure.Persistence;

namespace Teddy.Infrastructure.Tests;

/// <summary>Made-up data (D12). Names get a unique suffix so parallel tests never collide.</summary>
internal static class TestData
{
    /// <summary>A followed account's figures before its first record.</summary>
    public static readonly ReturnsResponse NoReturns = new(0m, 0m, 0m, null, null, null, null, null, null);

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
        BudgetDbContext db, string name, int order, CancellationToken cancellationToken, decimal opening = 0m, bool archived = false,
        CategoryKind kind = CategoryKind.Spending)
    {
        var category = new Category { Name = name, SortOrder = order, OpeningBalance = opening, ArchivedAt = archived ? DateTimeOffset.UtcNow : null, Kind = kind };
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

    /// <summary>Saves a rubro under a concept of the category (the concept made if it isn't there) and returns its id.</summary>
    public static async Task<Guid> SavedRubroAsync(
        BudgetDbContext db, Guid category, string concept, string name, CancellationToken cancellationToken, int conceptOrder = 0, int order = 0, bool archived = false,
        Guid? account = null)
    {
        var parent = await db.Concepts.SingleOrDefaultAsync(c => c.CategoryId == category && c.Name == concept, cancellationToken)
            ?? db.Concepts.Add(new Concept { CategoryId = category, Name = concept, SortOrder = conceptOrder }).Entity;
        var rubro = new Rubro { Concept = parent, Name = name, SortOrder = order, ArchivedAt = archived ? DateTimeOffset.UtcNow : null, FedAccountId = account };
        db.Rubros.Add(rubro);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return rubro.Id;
    }

    /// <summary>Saves a month's shares.</summary>
    public static async Task SavedSharesAsync(BudgetDbContext db, DateOnly month, CancellationToken cancellationToken, params (Guid Category, decimal Share)[] shares)
    {
        db.BudgetAllocations.AddRange(shares.Select(s => new BudgetAllocation { Month = month, CategoryId = s.Category, Share = s.Share }));
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <summary>Saves a movement, recorded by the first member, made if there is none.</summary>
    public static async Task SavedMovementAsync(BudgetDbContext db, Guid rubro, DateOnly occurred, decimal amount, CancellationToken cancellationToken)
    {
        var member = await db.Members.Select(m => (Guid?)m.Id).FirstOrDefaultAsync(cancellationToken) ?? await SavedMemberAsync(db, cancellationToken);
        db.Movements.Add(new Movement { RubroId = rubro, OccurredOn = occurred, Amount = amount, CreatedBy = member, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <summary>Saves an account and returns its id.</summary>
    public static async Task<Guid> SavedAccountAsync(
        BudgetDbContext db, string name, AccountKind kind, CancellationToken cancellationToken, string? institution = null, bool followed = false, bool archived = false)
    {
        var account = new Account { Name = name, Kind = kind, Institution = institution, FollowsReturn = followed, ArchivedAt = archived ? DateTimeOffset.UtcNow : null };
        db.Accounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return account.Id;
    }

    /// <summary>Saves an account's entry (a record), noted by the first member, made if there is none, and returns its id.</summary>
    public static async Task<Guid> SavedAccountEntryAsync(
        BudgetDbContext db, Guid account, DateOnly on, decimal valueBefore, decimal contribution, CancellationToken cancellationToken)
    {
        var member = await db.Members.Select(m => (Guid?)m.Id).FirstOrDefaultAsync(cancellationToken) ?? await SavedMemberAsync(db, cancellationToken);
        var entry = new AccountEntry { AccountId = account, RecordedOn = on, ValueBefore = valueBefore, Contribution = contribution, CreatedBy = member };
        db.AccountEntries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return entry.Id;
    }
}
