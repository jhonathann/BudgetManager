using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The status of a top-level category's month (#91), by its kind (<see cref="CategoryKind"/>):
/// <list type="bullet">
/// <item>«Del mes»: spending is a cost: over once it spent <see cref="OverBy"/> or more beyond what was available (also
/// when it came in that far behind and nothing is spent yet), near the limit from <see cref="NearLimitShare"/> of what
/// was available. Less than a peso over is no overspending: the screens show whole pesos (#91).</item>
/// <item>A fund: over the same way, but never near a limit (spending most of what it built up is its purpose).</item>
/// <item>Savings: spending is putting money away: its target reached is a goal met, and it is never over nor near a
/// limit.</item>
/// </list>
/// </summary>
public static class CategoryStatuses
{
    /// <summary>The share of what was available, spent, from which a «Del mes» category is near its limit (85 %).</summary>
    public static readonly decimal NearLimitShare = 0.85m;

    /// <summary>How far past what was available a category must spend to be over: a whole peso.</summary>
    public static readonly decimal OverBy = 1m;

    public static CategoryStatus Of(decimal target, decimal available, decimal spent, CategoryKind kind)
    {
        if (kind == CategoryKind.Savings)
        {
            return spent <= 0 ? CategoryStatus.Idle : spent >= target ? CategoryStatus.GoalMet : CategoryStatus.OnTrack;
        }

        if (spent - available >= OverBy)
        {
            return CategoryStatus.Over;
        }

        // Not over: what was available covers what was spent, but for less than a peso.
        return spent <= 0 ? CategoryStatus.Idle
            : kind == CategoryKind.Spending && spent >= available * NearLimitShare ? CategoryStatus.NearLimit
            : CategoryStatus.OnTrack;
    }
}
