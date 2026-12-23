using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>How income reads on screen, in Spanish (D28). A new value fails loudly here.</summary>
public static class IncomeLabels
{
    /// <summary>The earner of the household's own income (no member).</summary>
    public const string Household = "Hogar";

    /// <summary>The rule for an income's amount (<see cref="IncomeAmounts"/>).</summary>
    public const string AmountRule = "Un ingreso es mayor que 0. " + RuleTexts.Amount;

    /// <summary>
    /// The style giving a person's colour to their avatar, card or share (#91): a member's, or the household's; anything
    /// else gets the plain tile.
    /// </summary>
    public static string? Swatch(string? color) =>
        color is not null && (MemberColors.Palette.Contains(color) || color == MemberColors.Household) ? $"--swatch: {color}" : null;

    /// <summary>A person's initial on their avatar ("—" for a name not read yet keeps the dash). Names are never empty.</summary>
    public static string Initial(string name) => name[..1].ToUpper(Formats.Spanish);

    public static string Kind(IncomeKind kind) => kind switch
    {
        IncomeKind.Salary => "Salario",
        IncomeKind.Bonus => "Bonificación",
        IncomeKind.Other => "Otro",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"No Spanish label for {nameof(IncomeKind)}.{kind}."),
    };
}
