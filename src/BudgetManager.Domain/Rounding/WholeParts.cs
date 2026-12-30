namespace BudgetManager.Domain.Rounding;

/// <summary>
/// A whole number shared out in whole parts that add up to it exactly (percentages of 100, #91; pesos of the month's
/// savings, #183): each part is rounded down, then the units left go one each to the parts that lost the most (on a tie
/// the larger part first, then the earlier one).
/// </summary>
public static class WholeParts
{
    /// <summary>Each weight's part of <paramref name="whole"/> (a whole number), in their order; all 0 when the weights don't add up to more than 0.</summary>
    public static decimal[] Of(decimal whole, IReadOnlyList<decimal> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        var sum = weights.Sum();
        if (sum <= 0m)
        {
            return new decimal[weights.Count];
        }

        var exact = weights.Select(w => w / sum * whole).ToList();
        var parts = exact.Select(decimal.Floor).ToArray();
        var left = (int)(whole - parts.Sum()); // at most one a part
        foreach (var at in Enumerable.Range(0, parts.Length).OrderByDescending(i => exact[i] - parts[i]).ThenByDescending(i => exact[i]).ThenBy(i => i).Take(left))
        {
            parts[at]++;
        }

        return parts;
    }
}
