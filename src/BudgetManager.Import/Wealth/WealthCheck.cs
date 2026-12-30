using BudgetManager.Domain.Wealth;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Wealth;

/// <summary>An account whose return is followed: what the app will calculate from its records, and what its tab says.</summary>
public sealed record FollowedCheck(string Name, ReturnFigures App, SheetFigures Sheet)
{
    /// <summary>Up to a peso apart (each record is rounded to the cent), and a hundredth of a point in the XIRR, is the same.</summary>
    public bool Matches => Near(App.PutIn, Sheet.PutIn, 1m) && Near(App.Value, Sheet.Value, 1m) && Near(App.Xirr, Sheet.Xirr, 0.0001m);

    private static bool Near(decimal? app, decimal? sheet, decimal apart) => app is { } a && sheet is { } s && Math.Abs(a - s) <= apart;
}

/// <summary>
/// The followed accounts' figures, for the user to judge (#182): each one's next to its tab's, and all together
/// (<see cref="Together"/>, their flows pooled) next to the sheet's own portfolio rate, an average weighted by value
/// (null when it isn't there).
/// </summary>
public sealed record WealthCheck(IReadOnlyList<FollowedCheck> Followed, ReturnFigures Together, decimal? SheetTogether)
{
    /// <summary>The investments workbook's tab with every account's figures.</summary>
    public const string Summary = "Summary";

    public static WealthCheck Of(IReadOnlyList<(string Name, AccountTab Tab)> followed, Workbook investments)
    {
        ArgumentNullException.ThrowIfNull(investments);
        var read = followed.Where(f => f.Tab.Records.Count > 0).ToList();
        return new WealthCheck(
            [.. read.Select(f => new FollowedCheck(f.Name, Returns.Of(f.Tab.Records), f.Tab.Sheet))],
            Returns.Pooled(read.Select(f => f.Tab.Records)),
            investments[Summary] is { } summary && Labels.Row(summary, "A", "TOTAL") is > 0 and var total ? CellAmounts.Value(summary["F", total]) : null);
    }
}
