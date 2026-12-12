namespace BudgetManager.Domain.Budgeting;

/// <summary>A payment received. It funds the budget of the month it's received in (D14).</summary>
public class IncomeEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Who earned it; null for household income.</summary>
    public Guid? MemberId { get; set; }

    public IncomeKind Kind { get; set; }

    public DateOnly ReceivedOn { get; set; }

    public decimal Amount { get; set; }

    public string? Description { get; set; }

    public Guid CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum IncomeKind
{
    Salary,
    Bonus,
    Other,
}
