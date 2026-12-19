using BudgetManager.Domain.Budgeting;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>How income reads on screen, in Spanish (D28). A new value fails loudly here.</summary>
public static class IncomeLabels
{
    /// <summary>The earner of the household's own income (no member).</summary>
    public const string Household = "Hogar";

    /// <summary>The rule for an income's amount (<see cref="IncomeAmounts"/>).</summary>
    public const string AmountRule = "Un ingreso es mayor que 0. " + RuleTexts.Amount;

    public static string Kind(IncomeKind kind) => kind switch
    {
        IncomeKind.Salary => "Salario",
        IncomeKind.Bonus => "Bonificación",
        IncomeKind.Other => "Otro",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"No Spanish label for {nameof(IncomeKind)}.{kind}."),
    };
}
