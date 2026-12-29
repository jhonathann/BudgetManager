namespace BudgetManager.Domain.Accounts;

/// <summary>
/// Where money lives, or what the family owns or owes (D35): a bank account, a card, cash, a savings fund, an investment,
/// a pension, an asset or a debt. Its value over time is in its <see cref="AccountEntry"/> rows.
/// </summary>
public class Account
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public AccountKind Kind { get; set; }

    /// <summary>The bank or provider: the account's group in «Patrimonio» (D35).</summary>
    public string? Institution { get; set; }

    /// <summary>Null means shared by the household.</summary>
    public Guid? OwnerMemberId { get; set; }

    /// <summary>Whether its contributions are kept and its gain and XIRR shown in «Inversiones», whatever its kind (D35).</summary>
    public bool FollowsReturn { get; set; }

    /// <summary>What is paid into it automatically each month, if anything: left out of the savings split (D35).</summary>
    public decimal? FixedMonthlyContribution { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>How the family uses an account, rather than what it technically is (D35).</summary>
public enum AccountKind
{
    Bank,
    CreditCard,
    Cash,
    Investment,
    Pension,

    /// <summary>A savings fund (an emergency fund, a protection fund).</summary>
    Savings,

    /// <summary>A property or a vehicle: a value the family sets.</summary>
    Asset,

    /// <summary>A loan: its value is what is owed.</summary>
    Debt,
}
