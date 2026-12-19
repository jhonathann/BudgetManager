using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Movements;

/// <summary>
/// The rule for a movement's amount (D17): a valid amount (<see cref="Amounts"/>) that isn't 0, positive for a purchase
/// and negative for a refund. The movement screen checks its form with it too.
/// </summary>
public static class MovementAmounts
{
    public static bool IsValid(decimal amount) => amount != 0 && Amounts.IsValid(amount);

    /// <summary>The amount as it is, or a refusal naming the request field.</summary>
    public static decimal Valid(decimal amount, string field)
    {
        Amounts.Valid(amount, field);
        if (amount == 0)
        {
            throw new InvalidValueException(field, "A movement isn't 0: positive for a purchase, negative for a refund.");
        }

        return amount;
    }
}
