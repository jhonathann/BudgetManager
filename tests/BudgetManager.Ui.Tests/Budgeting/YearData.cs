namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>Made-up year figures (D12) for «Resumen»'s tests.</summary>
internal static class YearData
{
    /// <summary>A year's twelve months, January first: these months' amounts, the rest 0.</summary>
    public static decimal[] Months(params (int Month, decimal Amount)[] amounts)
    {
        var months = new decimal[12];
        foreach (var (month, amount) in amounts)
        {
            months[month - 1] = amount;
        }

        return months;
    }

    /// <summary>What was left at each month's end, carried on from an opening balance (made-up figures that add up, as the API's).</summary>
    public static decimal[] Balances(decimal opening, IReadOnlyList<decimal> targets, IReadOnlyList<decimal> spent)
    {
        var left = new decimal[12];
        for (var i = 0; i < 12; i++)
        {
            left[i] = (i == 0 ? opening : left[i - 1]) + targets[i] - spent[i];
        }

        return left;
    }
}
