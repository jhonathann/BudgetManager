using BudgetManager.Domain.Budgeting;
using Microsoft.EntityFrameworkCore;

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

    /// <summary>What was received in each month from <paramref name="first"/> to <paramref name="last"/>, by the month's first day (months with none left out).</summary>
    public static async Task<Dictionary<DateOnly, decimal>> ReceivedByMonthAsync(this IQueryable<IncomeEntry> entries, DateOnly first, DateOnly last, CancellationToken cancellationToken) =>
        (await entries.ReceivedFrom(first, last)
            .GroupBy(i => new { i.ReceivedOn.Year, i.ReceivedOn.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(i => i.Amount) })
            .ToListAsync(cancellationToken))
        .ToDictionary(i => new DateOnly(i.Year, i.Month, 1), i => i.Total);
}
