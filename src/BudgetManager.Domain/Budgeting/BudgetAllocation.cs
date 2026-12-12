namespace BudgetManager.Domain.Budgeting;

/// <summary>The share of a month's income assigned to a category (D14).</summary>
public class BudgetAllocation
{
    /// <summary>First day of the month.</summary>
    public DateOnly Month { get; set; }

    public Guid CategoryId { get; set; }

    /// <summary>From 0 to 1 (0.35 = 35%).</summary>
    public decimal Share { get; set; }
}
