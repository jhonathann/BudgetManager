namespace BudgetManager.Domain.Categories;

/// <summary>
/// What a top-level category's money is for (#91), which decides how Inicio judges and sums it
/// (<see cref="Budgeting.CategoryStatuses"/>).
/// </summary>
public enum CategoryKind
{
    /// <summary>«Del mes»: meant to be spent each month (groceries, bills); its status warns as it nears its limit.</summary>
    Monthly,

    /// <summary>«Fondo»: money that builds up over months (trips, treats), spent or not; only overspending is flagged.</summary>
    Fund,

    /// <summary>«Ahorro»: money put away; reaching its target is a goal met, and it is never overspent.</summary>
    Savings,
}
