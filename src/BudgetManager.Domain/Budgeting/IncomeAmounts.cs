using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The rule for an income's amount: more than 0, and a valid amount (<see cref="Amounts"/>). Movements allow negative
/// amounts (refunds), so this stays apart from <see cref="Amounts"/>. The income screen checks its form with it too.
/// </summary>
public static class IncomeAmounts
{
    public static bool IsValid(decimal amount) => amount > 0 && Amounts.IsValid(amount);

    /// <summary>The amount as it is, or a refusal naming the request field.</summary>
    public static decimal Valid(decimal amount, string field)
    {
        Amounts.Valid(amount, field);
        if (amount <= 0)
        {
            throw new InvalidValueException(field, "An income is more than 0.");
        }

        return amount;
    }
}
