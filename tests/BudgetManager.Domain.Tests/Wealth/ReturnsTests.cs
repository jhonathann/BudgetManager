using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

// Made-up amounts (D12). The expected rates were worked out on their own (actual days / 365, as a spreadsheet's XIRR).
public class ReturnsTests
{
    private static AccountRecord Put(int year, int month, int day, decimal valueBefore, decimal contribution) =>
        new(new DateOnly(year, month, day), valueBefore, contribution);

    [Fact]
    public void An_account_shows_what_was_put_in_its_value_its_gain_and_its_share()
    {
        var figures = Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2025, 6, 1, 1_020m, 500m), Put(2026, 1, 1, 1_650m, 0m)]);

        Assert.Equal((1_500m, 1_650m, 150m, 0.1m), (figures.PutIn, figures.Value, figures.Gain, figures.GainShare));
    }

    [Fact]
    public void A_year_that_ends_a_tenth_up_is_ten_percent()
    {
        Assert.Equal(0.1m, Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2026, 1, 1, 1_100m, 0m)]).Xirr);
    }

    [Fact]
    public void Withdrawals_come_back_on_their_day_as_a_spreadsheet_s_xirr_counts_them()
    {
        // Microsoft's own XIRR example (37.34%): 10,000 put in, then 2,750, 4,250, 3,250 taken out and 2,750 left.
        var figures = Returns.Of([
            Put(2008, 1, 1, 0m, 10_000m),
            Put(2008, 3, 1, 9_000m, -2_750m),
            Put(2008, 10, 30, 7_000m, -4_250m),
            Put(2009, 2, 15, 3_500m, -3_250m),
            Put(2009, 4, 1, 2_750m, 0m),
        ]);

        Assert.Equal(0.373363m, figures.Xirr);
    }

    [Fact]
    public void A_record_that_only_notes_the_value_changes_neither_what_was_put_in_nor_the_rate()
    {
        var plain = Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2026, 1, 1, 1_100m, 0m)]);
        var noted = Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m)]);

        Assert.Equal(plain, noted);
    }

    [Fact]
    public void Records_count_in_date_order_whatever_order_they_come_in()
    {
        AccountRecord[] records = [Put(2025, 1, 1, 0m, 1_000m), Put(2025, 6, 1, 1_020m, 500m), Put(2026, 1, 1, 1_650m, 0m)];

        Assert.Equal(Returns.Of(records), Returns.Of(records.Reverse()));
    }

    [Fact]
    public void An_opening_value_counts_as_put_in_that_day()
    {
        // The user's choice: an account first noted with money in it (or history that starts midway).
        var figures = Returns.Of([Put(2025, 1, 1, 10_000m, 0m), Put(2026, 1, 1, 11_000m, 0m)]);

        Assert.Equal((10_000m, 1_000m, 0.1m), (figures.PutIn, figures.Gain, figures.Xirr));
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)] // the user's choice: from 30 days of history
    public void The_rate_shows_once_the_records_span_thirty_days(int days, bool shown)
    {
        var start = new DateOnly(2025, 1, 1);

        var figures = Returns.Of([new(start, 0m, 1_000m), new(start.AddDays(days), 1_010m, 0m)]);

        Assert.Equal(10m, figures.Gain); // the gain shows either way
        Assert.Equal(shown, figures.Xirr is not null);
    }

    [Fact]
    public void Pooled_the_rate_counts_from_the_earliest_record_of_any_account()
    {
        // The older account spans 59 days: a younger one of 5 days doesn't hold the rate back.
        var older = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 3, 1, 1_020m, 0m) };
        var younger = new[] { Put(2025, 2, 20, 0m, 500m), Put(2025, 2, 25, 501m, 0m) };

        Assert.NotNull(Returns.Pooled([older, younger]).Xirr);
    }

    [Fact]
    public void Pooled_the_rate_counts_to_the_latest_record_of_any_account()
    {
        // One account stopped being noted after 19 days; the other goes on to 59: together they span 59.
        var stopped = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 1, 20, 1_005m, 0m) };
        var goingOn = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 3, 1, 1_020m, 0m) };

        Assert.NotNull(Returns.Pooled([stopped, goingOn]).Xirr);
    }

    [Fact]
    public void An_account_noted_empty_throughout_has_no_rate()
    {
        var figures = Returns.Of([Put(2025, 1, 1, 0m, 0m), Put(2025, 3, 1, 0m, 0m)]);

        Assert.Equal(new ReturnFigures(0m, 0m, 0m, null, null), figures); // nothing put in: not a 100% loss
    }

    [Fact]
    public void Several_accounts_pool_their_flows_rather_than_averaging_their_rates()
    {
        var first = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2026, 1, 1, 1_100m, 0m) }; // 10%
        var second = new[] { Put(2025, 7, 2, 0m, 1_000m), Put(2026, 1, 1, 1_050m, 0m) }; // 10.22%

        var together = Returns.Pooled([first, second]);

        Assert.Equal((2_000m, 2_150m, 150m), (together.PutIn, together.Value, together.Gain));
        Assert.Equal(0.100713m, together.Xirr); // the sheet's value-weighted average would say 10.11%
    }

    [Fact]
    public void Money_put_in_and_nothing_left_is_minus_one_hundred_percent()
    {
        Assert.Equal(-1m, Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2026, 1, 1, 0m, 0m)]).Xirr);
    }

    [Fact]
    public void Taking_out_more_than_was_put_in_leaves_no_share_but_still_a_rate()
    {
        var figures = Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2025, 6, 1, 1_250m, -1_200m), Put(2026, 1, 1, 100m, 0m)]);

        Assert.Equal((-200m, 300m, (decimal?)null, 0.786018m), (figures.PutIn, figures.Gain, figures.GainShare, figures.Xirr));
    }

    [Fact]
    public void A_value_that_came_from_nowhere_has_no_rate()
    {
        // Nothing was ever put in (an account first noted empty, then with money): there is no rate to find.
        Assert.Null(Returns.Of([Put(2025, 1, 1, 0m, 0m), Put(2026, 1, 1, 100m, 0m)]).Xirr);
    }

    [Fact]
    public void A_loss_beyond_what_the_search_covers_has_no_rate()
    {
        // Almost all of it gone in a year: below −99.99% a year, outside where the rate is searched.
        Assert.Null(Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2026, 1, 1, 0.01m, 0m)]).Xirr);
    }

    [Fact]
    public void Flows_too_far_apart_to_weigh_have_no_rate()
    {
        // Over decades the weights overflow at the search's edge: no rate rather than a wrong one.
        Assert.Null(Returns.Of([Put(1990, 1, 1, 0m, 1m), Put(2075, 1, 1, 5m, 1_000m), Put(2076, 1, 1, 1_100m, 0m)]).Xirr);
    }

    [Fact]
    public void No_records_is_nothing_put_in_nothing_worth_and_no_rate()
    {
        Assert.Equal(new ReturnFigures(0m, 0m, 0m, null, null), Returns.Pooled([[], []]));
    }

    [Fact]
    public void An_account_has_at_most_one_record_a_day()
    {
        Assert.Throws<ArgumentException>(() => Returns.Of([Put(2025, 1, 1, 0m, 1_000m), Put(2025, 1, 1, 1_000m, 10m)]));
    }

    [Theory]
    [InlineData(-1, 0)]   // a value before below nothing
    [InlineData(100, -101)] // more taken out than there was
    public void An_account_is_never_worth_less_than_nothing(int valueBefore, int contribution)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Returns.Of([Put(2025, 1, 1, valueBefore, contribution)]));
    }

    [Fact]
    public void Its_arguments_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => Returns.Of(null!));
        Assert.Throws<ArgumentNullException>(() => Returns.Pooled(null!));
        Assert.Throws<ArgumentNullException>(() => Returns.Pooled([null!]));
        Assert.Throws<ArgumentNullException>(() => Returns.OverLastMonths(null!, 6));
    }

    [Fact]
    public void Over_the_last_six_months_each_account_starts_from_its_value_then()
    {
        // From the value noted on 1 July (1,040) to the latest (1,100) on 1 January: 184 days.
        var account = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m) };

        Assert.Equal(0.11769m, Returns.OverLastMonths([account], 6));
    }

    [Fact]
    public void Over_the_last_months_an_account_starts_from_its_latest_record_on_or_before_then()
    {
        // Six months before 1 January is 1 July: the record of 15 June is the account's start, with its value after.
        var account = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 6, 15, 1_000m, 40m), Put(2026, 1, 1, 1_100m, 0m) };
        var fromThen = Returns.Of([Put(2025, 6, 15, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m)]);

        Assert.Equal(fromThen.Xirr, Returns.OverLastMonths([account], 6));
    }

    [Fact]
    public void Over_the_last_months_an_account_younger_than_the_window_joins_from_its_start()
    {
        var older = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m) };
        var younger = new[] { Put(2025, 10, 1, 0m, 500m), Put(2026, 1, 1, 510m, 0m) };
        var expected = Returns.Pooled([[Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m)], younger]);

        Assert.Equal(expected.Xirr, Returns.OverLastMonths([older, younger], 6));
    }

    [Fact]
    public void Over_the_last_months_the_window_ends_at_the_latest_record_of_any_account()
    {
        // The latest record is 1 January, so the window starts on 1 July, for the account noted last in September too.
        var current = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m) };
        var stale = new[] { Put(2025, 1, 1, 0m, 500m), Put(2025, 3, 1, 505m, 0m), Put(2025, 7, 1, 520m, 0m), Put(2025, 9, 1, 530m, 0m) };
        var expected = Returns.Pooled([
            [Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m)],
            [Put(2025, 7, 1, 520m, 0m), Put(2025, 9, 1, 530m, 0m)],
        ]);

        Assert.Equal(expected.Xirr, Returns.OverLastMonths([current, stale], 6));
    }

    [Fact]
    public void Over_the_last_months_an_account_that_starts_on_the_window_s_first_day_goes_back_that_far()
    {
        var account = new[] { Put(2025, 7, 1, 0m, 1_000m), Put(2026, 1, 1, 1_060m, 0m) };

        Assert.Equal(Returns.Of(account).Xirr, Returns.OverLastMonths([account], 6));
    }

    [Fact]
    public void Over_the_last_months_an_account_with_no_records_changes_nothing()
    {
        var account = new[] { Put(2025, 1, 1, 0m, 1_000m), Put(2025, 7, 1, 1_040m, 0m), Put(2026, 1, 1, 1_100m, 0m) };

        Assert.Equal(Returns.OverLastMonths([account], 6), Returns.OverLastMonths([[], account], 6));
    }

    [Fact]
    public void Over_the_last_months_there_is_no_rate_when_no_account_goes_back_that_far()
    {
        // It would only repeat the rate since the start.
        var account = new[] { Put(2025, 9, 1, 0m, 1_000m), Put(2026, 1, 1, 1_030m, 0m) };

        Assert.Null(Returns.OverLastMonths([account], 6));
        Assert.Null(Returns.OverLastMonths([[]], 6));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-6)]
    public void Over_the_last_months_counts_at_least_one(int months)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Returns.OverLastMonths([[Put(2025, 1, 1, 0m, 1m)]], months));
    }
}
