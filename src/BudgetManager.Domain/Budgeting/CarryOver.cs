namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// What happened to one top-level category in one month.
/// </summary>
/// <param name="Income">Total household income received in the month.</param>
/// <param name="AllocationShare">Share of income assigned to the category, from 0 to 1 (0.35 = 35%).</param>
/// <param name="Spent">Total of the category's movements in the month. Refunds reduce it.</param>
public readonly record struct CategoryMonthInput(decimal Income, decimal AllocationShare, decimal Spent);

/// <summary>
/// Budget position of one top-level category at the end of a month.
/// </summary>
/// <param name="Target">The month's own budget: income × allocation share, to the cent (<see cref="AllocationShares.Target"/>).</param>
/// <param name="CarryIn">Remaining balance brought from the previous month (negative after overspending).</param>
/// <param name="Available">Target plus carry-in: what could be spent this month.</param>
/// <param name="Spent">What was spent this month.</param>
/// <param name="Remaining">Available minus spent. Becomes the next month's carry-in.</param>
public readonly record struct CategoryMonthBalance(
    decimal Target,
    decimal CarryIn,
    decimal Available,
    decimal Spent,
    decimal Remaining);

/// <summary>
/// Continuous carry-over per top-level category (decision D14): whatever is left over,
/// or overspent, in a month is added to the next month's budget, across years, with no reset.
/// </summary>
public static class CarryOver
{
    /// <summary>Calculates one month given the balance carried in from the previous month.</summary>
    public static CategoryMonthBalance CalculateMonth(CategoryMonthInput input, decimal carryIn)
    {
        if (input.Income < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(input), input.Income, "Income cannot be negative.");
        }

        if (input.AllocationShare is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(input), input.AllocationShare, "Allocation share must be between 0 and 1.");
        }

        var target = AllocationShares.Target(input.Income, input.AllocationShare);
        var available = target + carryIn;
        return new CategoryMonthBalance(target, carryIn, available, input.Spent, available - input.Spent);
    }

    /// <summary>
    /// Calculates consecutive months, feeding each month's remaining balance into the next.
    /// </summary>
    /// <param name="openingBalance">Balance before the first month (0 for a new category).</param>
    /// <param name="months">The months in chronological order.</param>
    public static IReadOnlyList<CategoryMonthBalance> Project(decimal openingBalance, IEnumerable<CategoryMonthInput> months)
    {
        ArgumentNullException.ThrowIfNull(months);

        var balances = new List<CategoryMonthBalance>();
        var carry = openingBalance;
        foreach (var month in months)
        {
            var balance = CalculateMonth(month, carry);
            balances.Add(balance);
            carry = balance.Remaining;
        }

        return balances;
    }
}
