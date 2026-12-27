using BudgetManager.Domain.Movements;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Movements;

/// <summary>Which movements a month has (the month they happened in), wherever they are counted (the list, and the monthly view, #26).</summary>
internal static class MovementQueries
{
    /// <summary>The movements that happened in the month starting <paramref name="month"/>.</summary>
    public static IQueryable<Movement> OccurredIn(this IQueryable<Movement> movements, DateOnly month) =>
        movements.OccurredFrom(month, month);

    /// <summary>The movements that happened in the months from <paramref name="first"/> to <paramref name="last"/> (first days).</summary>
    public static IQueryable<Movement> OccurredFrom(this IQueryable<Movement> movements, DateOnly first, DateOnly last)
    {
        var next = last.AddMonths(1);
        return movements.Where(m => m.OccurredOn >= first && m.OccurredOn < next);
    }

    /// <summary>
    /// What each rubro spent in each month from <paramref name="first"/> to <paramref name="last"/>, net of refunds, by
    /// the month's first day: one row for each rubro and month with movements.
    /// </summary>
    public static async Task<List<(Guid RubroId, DateOnly Month, decimal Total)>> SpentByRubroAndMonthAsync(
        this IQueryable<Movement> movements, DateOnly first, DateOnly last, CancellationToken cancellationToken) =>
        [.. (await movements.OccurredFrom(first, last)
                .GroupBy(m => new { m.RubroId, m.OccurredOn.Year, m.OccurredOn.Month })
                .Select(g => new { g.Key.RubroId, g.Key.Year, g.Key.Month, Total = g.Sum(m => m.Amount) })
                .ToListAsync(cancellationToken))
            .Select(s => (s.RubroId, new DateOnly(s.Year, s.Month, 1), s.Total))];
}
