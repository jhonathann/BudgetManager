namespace BudgetManager.Domain.Categories;

/// <summary>Top level of the tree. Budgets are allocated per category (D14).</summary>
public class Category
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Carry-over balance when tracking starts.</summary>
    public decimal OpeningBalance { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }

    public List<Concept> Concepts { get; set; } = [];
}
