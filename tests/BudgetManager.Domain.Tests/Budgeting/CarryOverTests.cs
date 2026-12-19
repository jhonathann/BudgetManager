using System.Globalization;
using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Domain.Tests.Budgeting;

// All amounts are made up (decision D12).
public class CarryOverTests
{
    [Fact]
    public void Target_is_income_times_allocation_share()
    {
        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(Income: 10_000_000m, AllocationShare: 0.35m, Spent: 0m), carryIn: 0m);

        Assert.Equal(3_500_000m, balance.Target);
    }

    [Fact]
    public void Target_is_rounded_to_the_cent_as_the_screens_show_it()
    {
        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(Income: 1_000_000.15m, AllocationShare: 0.3333m, Spent: 0m), carryIn: 0m);

        Assert.Equal(333_300.05m, balance.Target); // 333,300.049995: the carry-over adds what was shown, not hidden fractions
        Assert.Equal(333_300.05m, balance.Remaining);
    }

    [Fact]
    public void Carry_in_adds_to_what_is_available()
    {
        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(10_000_000m, 0.10m, Spent: 0m), carryIn: 250_000m);

        Assert.Equal(1_000_000m, balance.Target);
        Assert.Equal(1_250_000m, balance.Available);
    }

    [Fact]
    public void Remaining_is_available_minus_spent()
    {
        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(10_000_000m, 0.10m, Spent: 400_000m), carryIn: 0m);

        Assert.Equal(600_000m, balance.Remaining);
    }

    [Fact]
    public void Overspending_leaves_a_negative_remaining()
    {
        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(10_000_000m, 0.10m, Spent: 1_300_000m), carryIn: 0m);

        Assert.Equal(-300_000m, balance.Remaining);
    }

    [Fact]
    public void Project_feeds_each_remaining_into_the_next_month()
    {
        CategoryMonthInput[] months =
        [
            new(Income: 10_000_000m, AllocationShare: 0.10m, Spent: 800_000m),   // 1,000,000 budget → +200,000
            new(Income: 10_000_000m, AllocationShare: 0.10m, Spent: 1_500_000m), // 1,200,000 available → -300,000
            new(Income: 12_000_000m, AllocationShare: 0.10m, Spent: 500_000m),   // 900,000 available → +400,000
        ];

        var balances = CarryOver.Project(openingBalance: 0m, months);

        Assert.Equal([200_000m, -300_000m, 400_000m], balances.Select(b => b.Remaining));
        Assert.Equal([0m, 200_000m, -300_000m], balances.Select(b => b.CarryIn));
    }

    [Fact]
    public void Project_starts_from_the_opening_balance()
    {
        var balances = CarryOver.Project(openingBalance: -150_000m, [new CategoryMonthInput(10_000_000m, 0.05m, Spent: 0m)]);

        Assert.Equal(350_000m, balances.Single().Remaining);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public void Allocation_shares_of_exactly_0_and_100_percent_are_accepted(string share)
    {
        var value = decimal.Parse(share, CultureInfo.InvariantCulture);

        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(10_000_000m, value, Spent: 0m), carryIn: 0m);

        Assert.Equal(10_000_000m * value, balance.Target);
    }

    [Fact]
    public void Income_of_zero_is_accepted()
    {
        var balance = CarryOver.CalculateMonth(new CategoryMonthInput(Income: 0m, AllocationShare: 0.10m, Spent: 50_000m), carryIn: 100_000m);

        Assert.Equal(0m, balance.Target);
        Assert.Equal(50_000m, balance.Remaining);
    }

    [Fact]
    public void Project_rejects_a_missing_list_of_months() =>
        Assert.Throws<ArgumentNullException>(() => CarryOver.Project(openingBalance: 0m, months: null!));

    [Theory]
    [InlineData("-0.01")]
    [InlineData("1.01")]
    public void Allocation_share_outside_0_to_1_is_rejected(string share)
    {
        var input = new CategoryMonthInput(10_000_000m, decimal.Parse(share, CultureInfo.InvariantCulture), Spent: 0m);

        Assert.Throws<ArgumentOutOfRangeException>(() => CarryOver.CalculateMonth(input, carryIn: 0m));
    }

    [Fact]
    public void Negative_income_is_rejected()
    {
        var input = new CategoryMonthInput(Income: -1m, AllocationShare: 0.10m, Spent: 0m);

        Assert.Throws<ArgumentOutOfRangeException>(() => CarryOver.CalculateMonth(input, carryIn: 0m));
    }
}
