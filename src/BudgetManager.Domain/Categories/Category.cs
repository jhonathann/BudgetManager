namespace BudgetManager.Domain.Categories;

/// <summary>Top level of the tree. Budgets are allocated per category (D14).</summary>
public class Category
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Carry-over balance when tracking starts.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>Its colour on the screens (#91): one of <see cref="CategoryColors.Palette"/>. New categories are given
    /// theirs (<see cref="CategoryColors.FirstFree"/>); this default only stands in where none was given.</summary>
    public string Color { get; set; } = CategoryColors.Palette[0];

    /// <summary>What its money is for (#91): spent each month, a fund that builds up, or savings.</summary>
    public CategoryKind Kind { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }

    public List<Concept> Concepts { get; set; } = [];
}
