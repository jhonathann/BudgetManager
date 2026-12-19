using BudgetManager.Domain.Categories;

namespace BudgetManager.Infrastructure.Categories;

/// <summary>The family's order of categories (D17), wherever they are listed: their position, then name, then id.</summary>
internal static class CategoryOrder
{
    public static IOrderedQueryable<Category> InFamilyOrder(this IQueryable<Category> categories) =>
        categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id);
}
