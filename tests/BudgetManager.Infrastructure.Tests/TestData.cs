using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;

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
}
