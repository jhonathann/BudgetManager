namespace BudgetManager.Domain.Budgeting;

/// <summary>How a top-level category's month is going, as Inicio tags it (#91).</summary>
public enum CategoryStatus
{
    /// <summary>Nothing spent (net of refunds), and nothing owed: «Sin gastos».</summary>
    Idle,

    /// <summary>Spending, below the near-the-limit line: «En curso».</summary>
    OnTrack,

    /// <summary>At least <see cref="CategoryStatuses.NearLimit"/> of what was available is spent, none of it over: «Casi al límite».</summary>
    NearLimit,

    /// <summary>More was spent than was available (what is left is negative): «Excedido».</summary>
    Over,

    /// <summary>A savings category that put away at least its target: «Meta cumplida».</summary>
    GoalMet,
}

/// <summary>
/// The status of a top-level category's month (#91). For an ordinary category spending is a cost: over once what is
/// left is negative (also when it came in overspent and nothing is spent yet), near the limit from
/// <see cref="NearLimit"/> of what was available. For a savings category spending is putting money away: its target
/// reached is a goal met, and it is never over nor near a limit.
/// </summary>
public static class CategoryStatuses
{
    /// <summary>The share of what was available, spent, from which an ordinary category is near its limit (85 %).</summary>
    public static readonly decimal NearLimit = 0.85m;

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
        return spent <= 0 ? CategoryStatus.Idle : spent >= available * NearLimit ? CategoryStatus.NearLimit : CategoryStatus.OnTrack;
    }
}
