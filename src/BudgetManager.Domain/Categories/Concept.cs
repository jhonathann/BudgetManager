namespace BudgetManager.Domain.Categories;

/// <summary>Middle level of the tree.</summary>
public class Concept
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid CategoryId { get; set; }

    public Category Category { get; set; } = null!;

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }

    public List<Rubro> Rubros { get; set; } = [];
}
