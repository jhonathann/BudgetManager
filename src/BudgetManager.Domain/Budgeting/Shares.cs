using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The rule for a category's share of a month's income (D17: <c>numeric(5,4)</c>, 0 to 1): a percentage from 0 to
/// 100 with at most 2 decimals (0.3525 is 35,25 %). A month's shares should add up to 1; that is a warning on screen,
/// not a rule. The budget screen checks its form with it too.
/// </summary>
public static class Shares
{
    public static bool IsValid(decimal share) => share >= 0 && share <= 1 && decimal.Round(share, 4) == share;

    /// <summary>The share as it is, or a refusal naming the request field.</summary>
    public static decimal Valid(decimal share, string field) =>
        IsValid(share) ? share : throw new InvalidValueException(field, "A share is from 0 to 1 (0% to 100%), with at most 4 decimals (2 in the percentage).");
}
