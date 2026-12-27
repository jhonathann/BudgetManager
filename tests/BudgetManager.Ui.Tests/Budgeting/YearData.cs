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
}
