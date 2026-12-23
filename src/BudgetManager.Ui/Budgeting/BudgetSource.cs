using BudgetManager.Contracts.Budgeting;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>Whose budget a month uses (#91): its own, an earlier month's, none ever saved, or it comes before the budget starts.</summary>
public enum BudgetSourceKind
{
    Own,
    Inherited,
    None,
    BeforeStart,
}

/// <summary>
/// Where a month's shares come from, worked out once for the label, the note and the editor (#91): the kind, the month
/// it names (the earlier month's budget, or the budget's start), and the hero's label.
/// </summary>
public sealed record BudgetSource(BudgetSourceKind Kind, DateOnly? From, string Label)
{
    public static BudgetSource Of(AllocationMonthResponse month)
    {
        ArgumentNullException.ThrowIfNull(month);
        return month switch
        {
            { BudgetStartsOn: { } start } when start > month.Month => new(BudgetSourceKind.BeforeStart, start, "Antes del inicio del presupuesto"),
            { SharesFrom: null } => new(BudgetSourceKind.None, null, "Sin presupuesto guardado"),
            { SharesFrom: { } from } when from == month.Month => new(BudgetSourceKind.Own, from, "Presupuesto propio de este mes"),
            _ => new(BudgetSourceKind.Inherited, month.SharesFrom, $"Usando el presupuesto de {Formats.MonthInText(month.SharesFrom!.Value)}"), // an earlier month's
        };
    }
}
