namespace BudgetManager.Domain.Accounts;

/// <summary>Where money lives: a bank account, card, cash, or an investment.</summary>
public class Account
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public AccountKind Kind { get; set; }

    public string? Institution { get; set; }

    /// <summary>Null means shared by the household.</summary>
    public Guid? OwnerMemberId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }
}

public enum AccountKind
{
    Bank,
    CreditCard,
    Cash,
    Investment,
    Pension,
}
