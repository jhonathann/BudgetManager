using Teddy.Domain.Wealth;

namespace Teddy.Domain.Tests.Wealth;

// #227. Made-up amounts (D12). The expected figures were worked out on their own (the changes' standard deviation, × √(365 / 30)
// for changes 30 days apart).
public class VolatilityTests
{
    private static readonly DateOnly Start = new(2025, 1, 1);

    // Thirteen changes of 30 days each: 390 days.
    private static readonly decimal[] Uneven = [0.02m, -0.01m, 0.03m, 0.01m, -0.02m, 0.02m, 0.01m, 0.03m, -0.01m, 0.02m, 0m, 0.02m, 0.01m];

    // An account that opens with 1,000 and changes by each share after its days, with the same contribution each time.
    private static List<AccountRecord> Account(IEnumerable<(int Days, decimal Change)> changes, decimal contribution = 0m, DateOnly? start = null)
    {
        var records = new List<AccountRecord> { new(start ?? Start, 0m, 1_000m) };
        foreach (var (days, change) in changes)
        {
            records.Add(new(records[^1].On.AddDays(days), records[^1].ValueAfter * (1m + change), contribution));
        }

        return records;
    }

    private static IEnumerable<(int, decimal)> Monthly(params IEnumerable<decimal> changes) => changes.Select(c => (30, c));

    [Fact]
    public void It_is_the_changes_standard_deviation_as_a_yearly_figure()
    {
        Assert.Equal(0.055151m, Returns.Volatility([Account(Monthly(Uneven))]));
    }

    [Fact]
    public void Contributions_and_withdrawals_are_no_change()
    {
        Assert.Equal(0.055151m, Returns.Volatility([Account(Monthly(Uneven), contribution: 500m)]));
        Assert.Equal(0.055151m, Returns.Volatility([Account(Monthly(Uneven), contribution: -50m)]));
    }

    [Fact]
    public void A_change_over_more_days_counts_for_the_days_it_took()
    {
        // 1% every 30 days, one of them not noted: 2% in 60 days is the same pace, not a better month.
        Assert.Equal(0m, Returns.Volatility([Account([.. Monthly(Enumerable.Repeat(0.01m, 6)), (60, 0.02m), .. Monthly(Enumerable.Repeat(0.01m, 6))])]));
    }

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, false)]
    public void Records_fewer_than_twenty_days_apart_count_as_one(int days, bool asOne)
    {
        // The sixth change in two records: up 50%, then down to what it was to be.
        var split = Account([.. Monthly(Uneven[..5]), (30 - days, 0.5m), (days, (1.02m / 1.5m) - 1m), .. Monthly(Uneven[6..])]);

        Assert.Equal(asOne, Returns.Volatility([split]) == 0.055151m);
    }

    [Fact]
    public void There_is_none_until_the_records_go_back_a_year()
    {
        var year = Account([.. Monthly(Uneven[..11]), (35, 0.02m)]); // 1 January 2025 to 1 January 2026

        Assert.NotNull(Returns.Volatility([year]));
        Assert.NotNull(Returns.TwelveMonthsVolatility([year]));
        var aDayShort = Account([.. Monthly(Uneven[..11]), (34, 0.02m)]);
        Assert.Null(Returns.Volatility([aDayShort]));
        Assert.Null(Returns.TwelveMonthsVolatility([aDayShort]));
    }

    [Fact]
    public void A_year_counts_from_the_first_record_even_when_it_counts_as_one_with_the_next()
    {
        // 5 January 2025, a contribution noted on the 10th, then the 5th of each month to 5 January 2026.
        List<AccountRecord> account = [new(new(2025, 1, 5), 0m, 1_000m), new(new(2025, 1, 10), 1_001m, 500m)];
        account.AddRange(Enumerable.Range(1, 12).Select(i => new AccountRecord(new DateOnly(2025, 1, 5).AddMonths(i), 1_501m + (i % 2 * 20m), 0m)));

        Assert.NotNull(Returns.Volatility([account]));
        Assert.Equal(Returns.Volatility([account]), Returns.TwelveMonthsVolatility([account]));
    }

    [Fact]
    public void There_is_none_until_there_is_a_year_with_money()
    {
        // First noted at nothing, and the money put in two months later: eleven months of it.
        var late = Account(Monthly(Uneven));
        late = [new(Start, 0m, 0m), .. late.Select(r => r with { On = r.On.AddDays(60) }).SkipLast(2)];

        Assert.True(late[^1].On >= Start.AddYears(1));
        Assert.Null(Returns.Volatility([late]));
        Assert.Null(Returns.TwelveMonthsVolatility([late]));
    }

    [Fact]
    public void Over_the_last_twelve_months_there_is_none_for_an_account_that_held_nothing_then()
    {
        // A year of money, all taken out for two months, and ten months back: as its XIRR over the last twelve months.
        var account = Account(Monthly(Uneven));
        account[^1] = account[^1] with { Contribution = -account[^1].ValueBefore };
        account.AddRange(Account(Monthly(Uneven[..10]), start: account[^1].On.AddDays(65)));

        Assert.Null(Returns.TwelveMonthsXirr([account]));
        Assert.Null(Returns.TwelveMonthsVolatility([account]));
        Assert.NotNull(Returns.Volatility([account]));
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(7, false)]
    public void There_is_none_with_fewer_than_eight_changes(int changes, bool shown)
    {
        var account = Account(Enumerable.Range(0, changes).Select(i => (60, i * 0.01m)));

        Assert.Equal(shown, Returns.Volatility([account]) is not null);
    }

    [Fact]
    public void Over_the_last_twelve_months_what_came_before_does_not_count()
    {
        // A wild year, then Uneven's: its window starts at the latest record on or before a year before the last.
        var account = Account(Monthly([0.2m, -0.2m, 0.3m, -0.1m, 0.2m, -0.2m, 0.1m, .. Uneven]));

        Assert.Equal(0.055151m, Returns.TwelveMonthsVolatility([account]));
        Assert.Equal(0.411981m, Returns.Volatility([account]));
    }

    [Fact]
    public void Accounts_together_are_what_their_money_did_together()
    {
        // What one gains the other loses, the same days: together nothing moved.
        List<AccountRecord> Side(int sign) => [.. Enumerable.Range(0, 14).Select(i => new AccountRecord(Start.AddDays(30 * i), 1_000m + (sign * (i % 2) * 100m), 0m))];

        Assert.Equal(0m, Returns.Volatility([Side(1), Side(-1)]));
        Assert.True(Returns.Volatility([Side(1)]) > 0.3m);
    }

    [Fact]
    public void Accounts_noted_on_different_days_count_together()
    {
        // The second, which moves half as much, is noted five days after the first each time.
        var first = Account(Monthly(Uneven));
        var second = Account(Monthly(Uneven.Select(c => c / 2m)), start: Start.AddDays(5));

        Assert.Equal(0.041516m, Returns.Volatility([first, second]));
    }

    [Fact]
    public void Losing_it_all_is_a_change_like_any_other()
    {
        var account = Account(Monthly(Uneven[..6]));
        account.Add(new(account[^1].On.AddDays(30), 0m, 1_000m)); // worth nothing, and money put in that day
        account.AddRange(Account(Monthly(Uneven[7..]), start: account[^1].On).Skip(1));

        Assert.Equal(0.978647m, Returns.Volatility([account]));
    }

    [Fact]
    public void An_account_that_joins_later_brings_its_money_in_it_gains_nothing_with_it()
    {
        var flat = Account(Monthly(Enumerable.Repeat(0m, 13)));
        var joined = new List<AccountRecord> { new(Start.AddDays(150), 5_000m, 1_000m), new(Start.AddDays(180), 6_000m, 0m) };

        Assert.Equal(0m, Returns.Volatility([flat, joined]));
    }

    [Fact]
    public void Time_without_money_is_no_calm_month()
    {
        // All taken out after the thirteenth change, and back in 90 days later: those days aren't counted.
        var account = Account(Monthly(Uneven));
        account[^1] = account[^1] with { Contribution = -account[^1].ValueBefore };
        account.Add(new(account[^1].On.AddDays(45), 0m, 0m));
        account.Add(new(account[^1].On.AddDays(45), 0m, 2_000m));

        Assert.Equal(0.055151m, Returns.Volatility([account]));
    }

    [Fact]
    public void A_figure_too_large_to_say_anything_is_none()
    {
        // An account of a peso whose millions were noted as its value, not as a contribution.
        var account = Account(Monthly(Uneven));
        account[6] = account[6] with { Contribution = 1m - account[6].ValueBefore };
        account[7] = account[7] with { ValueBefore = 900_000_000m };

        Assert.Null(Returns.Volatility([account]));
    }

    [Fact]
    public void There_is_none_without_records()
    {
        Assert.Null(Returns.Volatility([]));
        Assert.Null(Returns.TwelveMonthsVolatility([[]]));
        Assert.Throws<ArgumentNullException>(() => Returns.Volatility(null!));
    }
}
