namespace BudgetManager.Domain.Categories;

/// <summary>
/// What a top-level category's money is for (#91), which decides how Inicio judges it
/// (<see cref="Budgeting.CategoryStatuses"/>).
/// </summary>
public enum CategoryKind
{
    /// <summary>«Del mes»: meant to be spent each month (groceries, bills); its status warns as it nears its limit.</summary>
    Spending,

    /// <summary>«Fondo»: money that builds up over months (trips, treats), spent or not; only overspending is flagged.</summary>
    Fund,

    /// <summary>«Ahorro»: money put away; reaching its target is a goal met, and it is never overspent.</summary>
    Savings,
}

/// <summary>What a category's kind decides beyond Inicio's statuses.</summary>
public static class CategoryKinds
{
    /// <summary>
    /// Whether its rubros may feed an account (D35, #181: what the budget logs there is offered as that account's
    /// contribution): only a savings category's. Its rubros' links go when it stops being one.
    /// </summary>
    public static bool FeedsAccounts(CategoryKind kind) => kind == CategoryKind.Savings;
}
