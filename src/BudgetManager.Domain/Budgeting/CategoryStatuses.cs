namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// The status of a top-level category's month (#91). For an ordinary category spending is a cost: over once what is
/// left is negative (also when it came in overspent and nothing is spent yet), near the limit from
/// <see cref="NearLimitShare"/> of what was available. For a savings category spending is putting money away: its target
/// reached is a goal met, and it is never over nor near a limit.
/// </summary>
public static class CategoryStatuses
{
    /// <summary>The share of what was available, spent, from which an ordinary category is near its limit (85 %).</summary>
    public static readonly decimal NearLimitShare = 0.85m;

    public static CategoryStatus Of(decimal target, decimal available, decimal spent, bool isSavings)
    {
        if (isSavings)
        {
            return spent <= 0 ? CategoryStatus.Idle : spent >= target ? CategoryStatus.GoalMet : CategoryStatus.OnTrack;
        }

        if (spent > available)
        {
            return CategoryStatus.Over;
        }

        // Not over: what was available covers what was spent, so above 0 spent it is above 0 too.
        return spent <= 0 ? CategoryStatus.Idle : spent >= available * NearLimitShare ? CategoryStatus.NearLimit : CategoryStatus.OnTrack;
    }
}
