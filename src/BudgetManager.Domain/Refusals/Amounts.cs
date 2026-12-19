namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The rule for money amounts people type (D17: <c>numeric(14,2)</c>, in COP): at most 2 decimals, and at most
/// 12 digits before them, either sign.
/// </summary>
public static class Amounts
{
    /// <summary>The largest amount a column holds.</summary>
    public static readonly decimal Largest = 999_999_999_999.99m;

    /// <summary>The amount as it is, or a refusal naming the request field (which says which amount it is).</summary>
    /// <param name="amount">What was typed.</param>
    /// <param name="field">The request field it came from, e.g. <c>openingBalance</c>.</param>
    public static decimal Valid(decimal amount, string field)
    {
        if (decimal.Round(amount, 2) != amount || Math.Abs(amount) > Largest)
        {
            throw new InvalidValueException(field, "An amount has at most 2 decimals and 12 digits before them.");
        }

        return amount;
    }
}
