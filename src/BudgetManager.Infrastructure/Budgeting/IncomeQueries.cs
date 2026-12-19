using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>Which income a month has (D14: an entry funds the month it's received in), wherever it is counted.</summary>
internal static class IncomeQueries
{
    /// <summary>The entries received in the month starting <paramref name="month"/>.</summary>
    public static IQueryable<IncomeEntry> ReceivedIn(this IQueryable<IncomeEntry> entries, DateOnly month) =>
        entries.ReceivedFrom(month, month);

    /// <summary>The entries received in the months from <paramref name="first"/> to <paramref name="last"/> (first days).</summary>
    public static IQueryable<IncomeEntry> ReceivedFrom(this IQueryable<IncomeEntry> entries, DateOnly first, DateOnly last)
    {
        var next = last.AddMonths(1);
        return entries.Where(i => i.ReceivedOn >= first && i.ReceivedOn < next);
    }
}
