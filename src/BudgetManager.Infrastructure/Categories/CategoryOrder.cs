using BudgetManager.Domain.Categories;

namespace BudgetManager.Infrastructure.Categories;

/// <summary>The family's order of the tree (D17), wherever it is listed: position among siblings, then name, then id.</summary>
internal static class CategoryOrder
{
    public static IOrderedQueryable<Category> InFamilyOrder(this IQueryable<Category> categories) =>
        categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id);

    public static IOrderedQueryable<Concept> InFamilyOrder(this IQueryable<Concept> concepts) =>
        concepts.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id);

    public static IOrderedQueryable<Rubro> InFamilyOrder(this IQueryable<Rubro> rubros) =>
        rubros.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id);
}
