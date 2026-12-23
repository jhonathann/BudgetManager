using BudgetManager.Contracts.Budgeting;
using BudgetManager.Ui.Shell;
using MudBlazor;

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
/// Where a month's shares come from, worked out once for the hero's label, the notes and the editor (#91): the kind, the
/// month it names (the earlier month whose budget it uses, or the budget's start; none for its own or none saved), and
/// how the label reads and looks (its text, its budget.css class and its icon), all decided here.
/// </summary>
public sealed record BudgetSource(BudgetSourceKind Kind, DateOnly? From, string Label, string CssClass, string Icon)
{
    public static BudgetSource Of(AllocationMonthResponse month)
    {
        ArgumentNullException.ThrowIfNull(month);
        return month switch
        {
            { BudgetStartsOn: { } start } when start > month.Month =>
                new(BudgetSourceKind.BeforeStart, start, "Antes del inicio del presupuesto", "before-start", Icons.Material.Outlined.Info),
            { SharesFrom: null } => new(BudgetSourceKind.None, null, "Sin presupuesto guardado", "none", Icons.Material.Outlined.Info),
            { SharesFrom: { } from } when from == month.Month =>
                new(BudgetSourceKind.Own, null, "Presupuesto propio de este mes", "own", Icons.Material.Filled.Check),
            _ => new(BudgetSourceKind.Inherited, month.SharesFrom, $"Usando el presupuesto de {Formats.MonthInText(month.SharesFrom!.Value)}", "inherited",
                Icons.Material.Filled.Link), // an earlier month's
        };
    }
}
