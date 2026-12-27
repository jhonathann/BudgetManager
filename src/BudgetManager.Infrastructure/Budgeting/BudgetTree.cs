using BudgetManager.Domain.Categories;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>
/// The whole category tree, archived items too, in the family's order, for the views that add up spending by category
/// (the monthly view, #26; the year view, #153). <see cref="CategoryOf"/> places each rubro under its category now.
/// </summary>
internal sealed record BudgetTree(
    IReadOnlyList<BudgetTree.TreeCategory> Categories, IReadOnlyList<BudgetTree.TreeItem> Concepts, IReadOnlyList<BudgetTree.TreeItem> Rubros,
    IReadOnlyDictionary<Guid, Guid> CategoryOf)
{
    /// <summary>Three small reads, in the caller's snapshot.</summary>
    public static async Task<BudgetTree> ReadAsync(BudgetDbContext db, CancellationToken cancellationToken)
    {
        var categories = await db.Categories.AsNoTracking().InFamilyOrder()
            .Select(c => new TreeCategory(c.Id, c.Name, c.ArchivedAt != null, c.OpeningBalance, c.Color, c.Kind))
            .ToListAsync(cancellationToken);
        var concepts = await db.Concepts.AsNoTracking().InFamilyOrder()
            .Select(c => new TreeItem(c.Id, c.Name, c.CategoryId, c.ArchivedAt != null))
            .ToListAsync(cancellationToken);
        var rubros = await db.Rubros.AsNoTracking().InFamilyOrder()
            .Select(r => new TreeItem(r.Id, r.Name, r.ConceptId, r.ArchivedAt != null))
            .ToListAsync(cancellationToken);
        var categoryOfConcept = concepts.ToDictionary(c => c.Id, c => c.ParentId);
        return new BudgetTree(categories, concepts, rubros, rubros.ToDictionary(r => r.Id, r => categoryOfConcept[r.ParentId]));
    }

    /// <summary>The categories in the order the views list them: the active ones, then the archived ones, each in the family's order.</summary>
    public IEnumerable<TreeCategory> ListedOrder => Categories.OrderBy(c => c.Archived); // stable

    /// <summary>
    /// Where a category was spent: its concepts with rubros that had movements (<paramref name="hadMovements"/>), and
    /// those rubros, in the family's order, archived ones too. A rubro's spending counts under the category it is in
    /// now (data-model.md, decision 2).
    /// </summary>
    public IEnumerable<(TreeItem Concept, IReadOnlyList<TreeItem> Rubros)> SpentUnder(Guid categoryId, Func<Guid, bool> hadMovements) =>
        Concepts.Where(c => c.ParentId == categoryId)
            .Select(c => (c, (IReadOnlyList<TreeItem>)[.. Rubros.Where(r => r.ParentId == c.Id && hadMovements(r.Id))]))
            .Where(c => c.Item2.Count > 0);

    internal sealed record TreeCategory(Guid Id, string Name, bool Archived, decimal OpeningBalance, string Color, CategoryKind Kind);

    internal sealed record TreeItem(Guid Id, string Name, Guid ParentId, bool Archived);
}
