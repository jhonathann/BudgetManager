using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Categories;

/// <summary>
/// A new order for the active items under one parent (or the active categories) lists each of them exactly once
/// (D17). Anything else means the list changed since it was shown, so the screen should reload it.
/// </summary>
public static class TreeOrder
{
    public static void Check(IReadOnlyCollection<Guid> active, IReadOnlyList<Guid> requested)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(requested);

        if (requested.Count != active.Count || requested.Distinct().Count() != requested.Count || !requested.All(active.Contains))
        {
            throw new ConflictException("The new order must list every active item exactly once; the list may have changed.");
        }
    }
}
