using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The status of a top-level category's month (#91), by its kind (<see cref="CategoryKind"/>):
/// <list type="bullet">
/// <item>«Del mes»: spending is a cost: over once it spent <see cref="OverBy"/> or more beyond what was available (also
/// when it came in that far behind and nothing is spent yet; <see cref="Overspent"/>), near the limit from
/// <see cref="NearLimitShare"/> of what was available. The screens show whole pesos, rounded (#91): over exactly when
/// what is left would show as at least «-$ 1»; less is «$ 0» and no overspending.</item>
/// <item>A fund: over the same way, but never near a limit (spending most of what it built up is its purpose).</item>
/// <item>Savings: spending is putting money away: its target reached (within half a peso, <see cref="ShowsAsNone"/>) is
/// a goal met, and it is never over nor near a limit.</item>
/// </list>
/// </summary>
public static class CategoryStatuses
{
    /// <summary>The share of what was available, spent, from which a «Del mes» category is near its limit (85 %).</summary>
    public static readonly decimal NearLimitShare = 0.85m;

    /// <summary>How far past what was available a category must spend to be over: half a peso, which shows as a peso.</summary>
    public static readonly decimal OverBy = 0.5m;

    /// <summary>Whether what was spent goes past what was available by <see cref="OverBy"/> or more.</summary>
    public static bool Overspent(decimal available, decimal spent) => spent - available >= OverBy;

    /// <summary>Whether what is left is short by <see cref="OverBy"/> or more (it shows as at least «-$ 1»).</summary>
    public static bool IsShort(decimal remaining) => -remaining >= OverBy;

    /// <summary>Whether a savings target is met: what is missing is under <see cref="OverBy"/> (at it, past it, or short by what shows as «$ 0»).</summary>
    public static bool GoalMet(decimal target, decimal saved) => target - saved < OverBy;

    /// <summary>
    /// Whether a difference is under half a peso either way, so it shows as «$ 0» (whole pesos, rounded): what is left
    /// or missing that small is none (#91).
    /// </summary>
    public static bool ShowsAsNone(decimal difference) => Math.Abs(difference) < OverBy;

    public static CategoryStatus Of(decimal target, decimal available, decimal spent, CategoryKind kind)
    {
        if (kind == CategoryKind.Savings)
        {
            // Met once what is missing is under half a peso: at its target, past it, or short by what shows as «$ 0».
            return spent <= 0 ? CategoryStatus.Idle : GoalMet(target, spent) ? CategoryStatus.GoalMet : CategoryStatus.OnTrack;
        }

        if (Overspent(available, spent))
        {
            return CategoryStatus.Over;
        }

        // Not over: what was available covers what was spent, or misses it by less than half a peso.
        return spent <= 0 ? CategoryStatus.Idle
            : kind == CategoryKind.Spending && spent >= available * NearLimitShare ? CategoryStatus.NearLimit
            : CategoryStatus.OnTrack;
    }
}
