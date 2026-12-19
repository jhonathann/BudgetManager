namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>A month is passed to the services that take one (budgeting, movements) as its first day; anything else is a mistake in the caller.</summary>
internal static class MonthArguments
{
    public static void RequireFirstDay(DateOnly month)
    {
        if (month.Day != 1)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "A month is passed as its first day.");
        }
    }
}
