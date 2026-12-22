using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The status of a top-level category's month (#91), by its kind (<see cref="CategoryKind"/>):
/// <list type="bullet">
/// <item>«Del mes»: spending is a cost: over once what is left is negative (also when it came in overspent and nothing
/// is spent yet), near the limit from <see cref="NearLimitShare"/> of what was available.</item>
/// <item>A fund: over the same way, but never near a limit (spending most of what it built up is its purpose).</item>
/// <item>Savings: spending is putting money away: its target reached is a goal met, and it is never over nor near a
/// limit.</item>
/// </list>
/// </summary>
public static class CategoryStatuses
{
    /// <summary>The share of what was available, spent, from which a «Del mes» category is near its limit (85 %).</summary>
    public static readonly decimal NearLimitShare = 0.85m;

    public static CategoryStatus Of(decimal target, decimal available, decimal spent, CategoryKind kind)
    {
        if (kind == CategoryKind.Savings)
        {
            return spent <= 0 ? CategoryStatus.Idle : spent >= target ? CategoryStatus.GoalMet : CategoryStatus.OnTrack;
        }

        if (spent > available)
        {
            return CategoryStatus.Over;
        }

        // Not over: what was available covers what was spent, so above 0 spent it is above 0 too.
        return spent <= 0 ? CategoryStatus.Idle
            : kind == CategoryKind.Spending && spent >= available * NearLimitShare ? CategoryStatus.NearLimit
            : CategoryStatus.OnTrack;
    }
}
