using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

/// <summary>How the month's savings are split across the accounts (D35, #183). Names and amounts are made up (D12).</summary>
public class SavingsSplitTests
{
    [Theory]
    [InlineData(2_000_000, 500_000, 1_500_000)]
    [InlineData(2_000_000.99, 0, 2_000_000)] // whole pesos
    [InlineData(2_000_000.10, 0.2, 1_999_999)]
    [InlineData(500_000, 700_000, 0)] // the fixed ones take it all
    [InlineData(-500_000, 0, 0)] // savings overspent before
    public void What_there_is_to_split_is_the_savings_less_the_fixed_contributions(decimal savings, decimal fixedOnes, decimal expected) =>
        Assert.Equal(expected, SavingsSplit.ToSplit(savings, fixedOnes));

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, 300_000, false)] // it gets its fixed one
    [InlineData(false, null, false)]
    public void An_account_followed_without_a_fixed_contribution_shares_them(bool followed, int? fixedOne, bool shares) =>
        Assert.Equal(shares, SavingsSplit.Shares(followed, fixedOne));

    [Fact]
    public void It_goes_first_between_the_institutions_by_their_average_then_between_each_one_s_accounts()
    {
        // Fondora averages 10 %, Banco 30 %: 1 to 3, though Fondora has two accounts.
        var parts = Split(1_000_000m, ("Fondora", 0.05m), ("Banco", 0.30m), ("fondora", 0.15m));

        Assert.Equal([62_500m, 750_000m, 187_500m], parts);
    }

    [Fact]
    public void The_accounts_without_an_institution_are_one_group()
    {
        Assert.Equal([250_000m, 250_000m, 500_000m], Split(1_000_000m, (null, 0.1m), (null, 0.1m), ("Banco", 0.1m)));
    }

    [Fact]
    public void An_account_with_no_return_or_not_above_0_gets_nothing()
    {
        // Fondora averages (30 − 10 + 10) / 3 = 10 %, the unknown one aside: as much as Banco. The two earning share its half.
        var parts = Split(800_000m, ("Fondora", 0.30m), ("Fondora", -0.10m), ("Fondora", 0.10m), ("Fondora", null), ("Banco", 0.10m), ("Banco", null));

        Assert.Equal([300_000m, 0m, 100_000m, 0m, 400_000m, 0m], parts);
    }

    [Theory]
    [InlineData(-0.10)] // an average of 0
    [InlineData(-0.30)]
    public void An_institution_whose_average_isn_t_above_0_gets_nothing(decimal losing)
    {
        Assert.Equal([0m, 0m, 0m, 900_000m], Split(900_000m, ("Fondora", 0.10m), ("Fondora", losing), ("Cero", 0m), ("Banco", 0.02m)));
    }

    [Fact]
    public void With_no_account_earning_nobody_gets_any()
    {
        SplitAccount[][] nobody =
        [
            [],
            [new(Guid.NewGuid(), "Fondora", -0.1m), new(Guid.NewGuid(), null, null)],
            [new(Guid.NewGuid(), "Fondora", 0.1m), new(Guid.NewGuid(), "Fondora", -0.1m)], // an average of 0
        ];

        Assert.All(nobody, accounts => Assert.Empty(SavingsSplit.Of(1_000_000m, accounts)));
        Assert.All(nobody, accounts => Assert.False(SavingsSplit.AnyEarning(accounts)));
        Assert.True(SavingsSplit.AnyEarning([new(Guid.NewGuid(), null, 0.1m)]));
    }

    [Theory]
    [InlineData(100, 34, 33, 33)] // a tie: the first one
    [InlineData(101, 34, 34, 33)]
    [InlineData(101.99, 34, 34, 33)] // the cents aren't split
    [InlineData(1, 1, 0, 0)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(-10, 0, 0, 0)]
    public void The_parts_are_whole_pesos_that_add_up(decimal amount, decimal a, decimal b, decimal c)
    {
        Assert.Equal([a, b, c], Split(amount, ("A", 0.1m), ("B", 0.1m), ("C", 0.1m)));
    }

    [Fact]
    public void The_pesos_left_go_to_the_parts_that_lost_the_most()
    {
        // 10 pesos at 1 : 5 : 6 are 0,83, 4,17 and 5: the first one gets the peso left.
        Assert.Equal([1m, 4m, 5m], Split(10m, ("A", 0.01m), ("B", 0.05m), ("C", 0.06m)));
    }

    [Theory]
    [InlineData("2026-12-11", "2026-12-10", null)] // before the calculation
    [InlineData("2026-12-11", "2026-12-11", "2026-12-11")]
    [InlineData("2026-12-11", "2026-12-31 2026-12-15", "2026-12-15")] // the first one
    [InlineData("2026-12-11", "2027-01-01", null)] // another month
    [InlineData("2027-01-03", "2026-12-31", "2026-12-31")] // calculated once the month was over: noted on its last day
    [InlineData("2027-01-03", "2026-12-30 2027-01-03", null)]
    [InlineData("2026-11-28", "2026-11-29", null)] // calculated ahead: the month before doesn't count
    [InlineData("2026-11-28", "2026-12-01", "2026-12-01")]
    public void A_part_is_noted_by_the_month_s_first_contribution_from_the_calculation_on(string calculated, string contributed, string? noted)
    {
        var records = contributed.Split(' ').Select(d => new AccountRecord(Day(d), 100m, 50m))
            .Append(new AccountRecord(new(2026, 12, 12), 100m, 0m)) // only a value
            .Append(new AccountRecord(new(2026, 12, 13), 100m, -20m)); // taken out

        Assert.Equal(noted is null ? null : Day(noted), SavingsSplit.NotedOn(new(2026, 12, 1), Day(calculated), records));

        static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    // Each account's part, in the accounts' order (0: none).
    private static List<decimal> Split(decimal amount, params (string? Institution, decimal? Xirr)[] accounts)
    {
        var listed = accounts.Select(a => new SplitAccount(Guid.CreateVersion7(), a.Institution, a.Xirr)).ToList();
        var parts = SavingsSplit.Of(amount, listed);
        Assert.DoesNotContain(0m, parts.Values);
        return [.. listed.Select(a => parts.GetValueOrDefault(a.Id))];
    }
}
