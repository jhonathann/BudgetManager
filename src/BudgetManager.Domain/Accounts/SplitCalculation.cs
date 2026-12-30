namespace BudgetManager.Domain.Accounts;

/// <summary>
/// A calculation of a month's savings split («Repartir el ahorro», D35, #183), kept as it was: noting a balance later moves the
/// returns, not these parts. A month can have several, each a new row; the last one counts.
/// </summary>
public class SplitCalculation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The month whose savings are split: its first day.</summary>
    public DateOnly Month { get; set; }

    public Guid CalculatedBy { get; set; }

    public DateTimeOffset CalculatedAt { get; set; }

    /// <summary>What each account gets; together, what was split.</summary>
    public ICollection<SplitPart> Parts { get; } = [];
}

/// <summary>An account's part of a <see cref="SplitCalculation"/>, in whole pesos.</summary>
public class SplitPart
{
    public Guid CalculationId { get; set; }

    public Guid AccountId { get; set; }

    public decimal Amount { get; set; }
}
