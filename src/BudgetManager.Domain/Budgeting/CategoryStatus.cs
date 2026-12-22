namespace BudgetManager.Domain.Budgeting;

/// <summary>How a top-level category's month is going, as Inicio tags it (#91).</summary>
public enum CategoryStatus
{
    /// <summary>Nothing spent (net of refunds), and nothing owed: «Sin gastos».</summary>
    Idle,

    /// <summary>Spending, below the near-the-limit line (a fund: anything up to what it has): «En curso».</summary>
    OnTrack,

    /// <summary>A «Del mes» category with at least <see cref="CategoryStatuses.NearLimitShare"/> of what was available spent, none of it over: «Casi al límite».</summary>
    NearLimit,

    /// <summary>More was spent than was available (what is left is negative): «Excedido».</summary>
    Over,

    /// <summary>A savings category that put away at least its target: «Meta cumplida».</summary>
    GoalMet,
}
