namespace BudgetManager.Domain.Categories;

/// <summary>Leaf of the tree. Every movement belongs to a rubro.</summary>
public class Rubro
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ConceptId { get; set; }

    public Concept Concept { get; set; } = null!;

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }
}
