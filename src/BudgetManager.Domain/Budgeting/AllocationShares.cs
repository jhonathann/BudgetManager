using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The rules for a category's share of a month's income (D17: <c>numeric(5,4)</c>, 0 to 1), used by the API, the
/// budget screen and the monthly view (#26):
/// <list type="bullet">
/// <item>A share is a percentage from 0 to 100 with at most 2 decimals (0.3525 is 35,25 %). A month's shares should
/// add up to 1; that is a warning on screen, not a rule.</item>
/// <item>A month saved has its own shares; a month never saved follows the last saved month before it
/// (<see cref="InForce"/>).</item>
/// <item>An archived category keeps the share it has, or drops to 0; it can't get another one
/// (<see cref="ArchivedMayHave"/>).</item>
/// <item>A category's target is the month's income × its share, to the cent, halves rounded up (<see cref="Target"/>).</item>
/// </list>
/// </summary>
public static class AllocationShares
{
    public static bool IsValid(decimal share) => share >= 0 && share <= 1 && decimal.Round(share, 4) == share;

    /// <summary>The share as it is, or a refusal naming the request field.</summary>
    public static decimal Valid(decimal share, string field) =>
        IsValid(share) ? share : throw new InvalidValueException(field, "A share is from 0 to 1 (0% to 100%), with at most 4 decimals (2 in the percentage).");

    /// <summary>
    /// The shares in force for <paramref name="month"/> (its first day): those of the last month saved at or before it
    /// (its own, when it was saved), by category; and that month, or null when none was saved by then. A category
    /// that month didn't list has no share (0). <paramref name="saved"/> is every saved row up to the month (later
    /// ones are ignored), so a range of months is answered from one read of everything up to its last month.
    /// </summary>
    public static (DateOnly? From, IReadOnlyDictionary<Guid, decimal> Shares) InForce(IReadOnlyCollection<BudgetAllocation> saved, DateOnly month)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var from = saved.Where(a => a.Month <= month).Select(a => (DateOnly?)a.Month).Max();
        return (from, saved.Where(a => a.Month == from).ToDictionary(a => a.CategoryId, a => a.Share));
    }

    /// <summary>Whether a month's shares add up to 100 % (the screens warn when they don't; nothing refuses it).</summary>
    public static bool AddUpToWhole(IEnumerable<decimal> shares) => shares.Sum() == 1;

    /// <summary>
    /// A category's target in pesos: the month's income × its share, to the cent, with a half cent rounded up (away
    /// from zero), the way money is rounded by hand. The screens and the monthly view (#26) all use this one.
    /// </summary>
    public static decimal Target(decimal income, decimal share) => decimal.Round(income * share, 2, MidpointRounding.AwayFromZero);

    /// <summary>Whether an archived category may have <paramref name="share"/>, given the share it <paramref name="had"/>.</summary>
    public static bool ArchivedMayHave(decimal share, decimal had) => share == 0 || share == had;
}
