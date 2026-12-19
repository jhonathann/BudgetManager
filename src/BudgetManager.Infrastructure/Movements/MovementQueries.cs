using BudgetManager.Domain.Movements;

namespace BudgetManager.Infrastructure.Movements;

/// <summary>Which movements a month has (the month they happened in), wherever they are counted (the list, and the monthly view, #26).</summary>
internal static class MovementQueries
{
    /// <summary>The movements that happened in the month starting <paramref name="month"/>.</summary>
    public static IQueryable<Movement> OccurredIn(this IQueryable<Movement> movements, DateOnly month)
    {
        var next = month.AddMonths(1);
        return movements.Where(m => m.OccurredOn >= month && m.OccurredOn < next);
    }
}
