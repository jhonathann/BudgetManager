using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Ui.Budgeting;

/// <summary>How income reads on screen, in Spanish (D28). A new value fails loudly here.</summary>
public static class IncomeLabels
{
    /// <summary>The earner of the household's own income (no member).</summary>
    public const string Household = "Hogar";

    public static string Kind(IncomeKind kind) => kind switch
    {
        IncomeKind.Salary => "Salario",
        IncomeKind.Bonus => "Bonificación",
        IncomeKind.Other => "Otro",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"No Spanish label for {nameof(IncomeKind)}.{kind}."),
    };
}
