using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

// Made-up amounts (D12). The expected rates were worked out on their own (actual days / 365, as a spreadsheet's XIRR).
public class ReturnsTests
{
    private static AccountRecord Record(int year, int month, int day, decimal valueBefore, decimal contribution) =>
        new(new DateOnly(year, month, day), valueBefore, contribution);

    [Fact]
    public void An_account_shows_what_was_put_in_its_value_its_gain_and_its_share()
    {
        var figures = Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2025, 6, 1, 1_020m, 500m), Record(2026, 1, 1, 1_650m, 0m)]);

        Assert.Equal((1_500m, 1_650m, 150m, 0.1m), (figures.PutIn, figures.Value, figures.Gain, figures.GainShare));
    }

    [Fact]
    public void A_year_that_ends_a_tenth_up_is_ten_percent()
    {
        Assert.Equal(0.1m, Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 1_100m, 0m)]).Xirr);
    }

    [Fact]
    public void Withdrawals_come_back_on_their_day_as_a_spreadsheet_s_xirr_counts_them()
    {
        // Microsoft's own XIRR example (37.34%): 10,000 put in, then 2,750, 4,250, 3,250 taken out and 2,750 left.
        var figures = Returns.Of([
            Record(2008, 1, 1, 0m, 10_000m),
            Record(2008, 3, 1, 9_000m, -2_750m),
            Record(2008, 10, 30, 7_000m, -4_250m),
            Record(2009, 2, 15, 3_500m, -3_250m),
            Record(2009, 4, 1, 2_750m, 0m),
        ]);

        Assert.Equal(0.373363m, figures.Xirr);
    }

    [Fact]
    public void A_record_that_only_notes_the_value_changes_neither_what_was_put_in_nor_the_rate()
    {
        var plain = Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 1_100m, 0m)]);
        var noted = Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m)]);

        Assert.Equal(plain, noted);
    }

    [Fact]
    public void Records_count_in_date_order_whatever_order_they_come_in()
    {
        AccountRecord[] records = [Record(2025, 1, 1, 0m, 1_000m), Record(2025, 6, 1, 1_020m, 500m), Record(2026, 1, 1, 1_650m, 0m)];

        Assert.Equal(Returns.Of(records), Returns.Of(records.Reverse()));
    }

    [Fact]
    public void An_opening_value_counts_as_put_in_that_day()
    {
        // The user's choice: an account first noted with money in it (or history that starts midway).
        var figures = Returns.Of([Record(2025, 1, 1, 10_000m, 0m), Record(2026, 1, 1, 11_000m, 0m)]);

        Assert.Equal((10_000m, 1_000m, 0.1m), (figures.PutIn, figures.Gain, figures.Xirr));
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)] // the user's choice: from 30 days of money in
    public void The_rate_shows_once_the_money_has_been_in_thirty_days(int days, bool shown)
    {
        var start = new DateOnly(2025, 1, 1);

        var figures = Returns.Of([new(start, 0m, 1_000m), new(start.AddDays(days), 1_010m, 0m)]);

        Assert.Equal(10m, figures.Gain); // the gain shows either way
        Assert.Equal(shown, figures.Xirr is not null);
    }

    [Fact]
    public void Pooled_the_rate_counts_from_the_first_money_put_in_any_account()
    {
        // The older account spans 59 days: a younger one of 5 days doesn't hold the rate back.
        var older = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 3, 1, 1_020m, 0m) };
        var younger = new[] { Record(2025, 2, 20, 0m, 500m), Record(2025, 2, 25, 501m, 0m) };

        Assert.NotNull(Returns.Pooled([older, younger]).Xirr);
    }

    [Fact]
    public void Pooled_the_rate_counts_to_the_latest_record_of_any_account()
    {
        // One account stopped being noted after 19 days; the other goes on to 59: together they span 59.
        var stopped = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 1, 20, 1_005m, 0m) };
        var goingOn = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 3, 1, 1_020m, 0m) };

        Assert.NotNull(Returns.Pooled([stopped, goingOn]).Xirr);
    }

    [Fact]
    public void An_account_noted_empty_throughout_has_no_rate()
    {
        var figures = Returns.Of([Record(2025, 1, 1, 0m, 0m), Record(2025, 3, 1, 0m, 0m)]);

        Assert.Equal(new ReturnFigures(0m, 0m, 0m, null, null), figures); // nothing put in: not a 100% loss
    }

    [Fact]
    public void Several_accounts_pool_their_flows_rather_than_averaging_their_rates()
    {
        var first = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 1_100m, 0m) }; // 10%
        var second = new[] { Record(2025, 7, 2, 0m, 1_000m), Record(2026, 1, 1, 1_050m, 0m) }; // 10.22%

        var together = Returns.Pooled([first, second]);

        Assert.Equal((2_000m, 2_150m, 150m), (together.PutIn, together.Value, together.Gain));
        Assert.Equal(0.100713m, together.Xirr); // the sheet's value-weighted average would say 10.11%
    }

    [Fact]
    public void Money_put_in_and_nothing_left_is_minus_one_hundred_percent()
    {
        Assert.Equal(-1m, Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 0m, 0m)]).Xirr);
    }

    [Fact]
    public void Taking_out_more_than_was_put_in_leaves_no_share_but_still_a_rate()
    {
        var figures = Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2025, 6, 1, 1_250m, -1_200m), Record(2026, 1, 1, 100m, 0m)]);

        Assert.Equal((-200m, 300m, (decimal?)null, 0.786018m), (figures.PutIn, figures.Gain, figures.GainShare, figures.Xirr));
    }

    [Fact]
    public void A_value_that_came_from_nowhere_has_no_rate()
    {
        // Nothing was ever put in (an account first noted empty, then with money): there is no rate to find.
        Assert.Null(Returns.Of([Record(2025, 1, 1, 0m, 0m), Record(2026, 1, 1, 100m, 0m)]).Xirr);
    }

    [Fact]
    public void A_loss_beyond_what_the_search_covers_has_no_rate()
    {
        // Almost all of it gone in a year: below −99.99% a year, outside where the rate is searched.
        Assert.Null(Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 0.01m, 0m)]).Xirr);
    }

    [Fact]
    public void Flows_too_far_apart_to_weigh_have_no_rate()
    {
        // Over decades the weights overflow at the search's edge: no rate rather than a wrong one.
        Assert.Null(Returns.Of([Record(1990, 1, 1, 0m, 1m), Record(2075, 1, 1, 5m, 1_000m), Record(2076, 1, 1, 1_100m, 0m)]).Xirr);
    }

    [Fact]
    public void No_records_is_nothing_put_in_nothing_worth_and_no_rate()
    {
        Assert.Equal(new ReturnFigures(0m, 0m, 0m, null, null), Returns.Pooled([[], []]));
    }

    [Fact]
    public void An_account_has_at_most_one_record_a_day()
    {
        Assert.Throws<ArgumentException>(() => Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2025, 1, 1, 1_000m, 10m)]));
    }

    [Theory]
    [InlineData(-1, 0)]   // a value before below nothing
    [InlineData(100, -101)] // more taken out than there was
    public void An_account_is_never_worth_less_than_nothing(int valueBefore, int contribution)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Returns.Of([Record(2025, 1, 1, valueBefore, contribution)]));
    }

    [Fact]
    public void A_single_record_is_what_was_put_in_with_no_gain_and_no_rate()
    {
        Assert.Equal(new ReturnFigures(1_000m, 1_000m, 0m, 0m, null), Returns.Of([Record(2025, 1, 1, 1_000m, 0m)]));
    }

    [Fact]
    public void A_rate_near_the_top_of_the_search_is_found_and_the_search_ends()
    {
        // 2.1 times in 30 days (a typo, say): near 1,000,000% a year two neighbouring numbers are further apart than the
        // search's precision, so it stops once the middle can't move.
        Assert.Equal(8_323.051387m, Returns.Of([Record(2025, 1, 1, 0m, 1_000m), Record(2025, 1, 31, 2_100m, 0m)]).Xirr);
    }

    [Fact]
    public void Two_valid_rates_are_no_single_rate()
    {
        // In 1,000, out 2,300 a year later, in 1,320 the year after, then almost nothing left: about 10% and 20% both
        // fit (the user's choice: «—» rather than either).
        var figures = Returns.Of([
            Record(2025, 1, 1, 0m, 1_000m),
            Record(2026, 1, 1, 2_300m, -2_300m),
            Record(2027, 1, 1, 0m, 1_320m),
            Record(2027, 1, 2, 0.5m, 0m),
        ]);

        Assert.Null(figures.Xirr);
    }

    [Fact]
    public void The_thirty_days_count_from_the_first_money_put_in()
    {
        // Noted empty on 1 January; money from 25 January: 11 days of money, though the records span 35 (the user's choice).
        var figures = Returns.Of([Record(2025, 1, 1, 0m, 0m), Record(2025, 1, 25, 0m, 1_000m), Record(2025, 2, 5, 1_100m, 0m)]);

        Assert.Null(figures.Xirr);
    }

    [Fact]
    public void A_day_s_flows_count_together_so_a_single_record_cancels_out()
    {
        // All of it lost, pooled with an account noted once (its money in and its value, the same day, cancel).
        var lost = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 0m, 0m) };
        var once = new[] { Record(2025, 6, 1, 500m, 0m) };

        Assert.Equal(-1m, Returns.Pooled([lost, once]).Xirr);
    }

    [Fact]
    public void Accounts_noted_once_each_put_nothing_in_over_time_and_have_no_rate()
    {
        // Each one's money in and its value cancel the same day: a month apart, there is still nothing to find.
        Assert.Null(Returns.Pooled([[Record(2025, 1, 1, 500m, 0m)], [Record(2025, 2, 10, 300m, 0m)]]).Xirr);
    }

    [Fact]
    public void A_final_value_of_nothing_doesn_t_stretch_the_thirty_days()
    {
        // In on 1 January, all of it out on 11 January, noted at nothing on 1 March: 10 days of money.
        Assert.Null(Returns.Of([Record(2026, 1, 1, 0m, 1_000m), Record(2026, 1, 11, 1_010m, -1_010m), Record(2026, 3, 1, 0m, 0m)]).Xirr);
    }

    [Theory]
    [InlineData(500)] // noted once with money in it: its money in and its value cancel the same day
    [InlineData(0)]   // noted empty
    public void An_account_with_no_money_moving_doesn_t_stretch_a_young_account_s_thirty_days(int noted)
    {
        var young = new[] { Record(2026, 2, 20, 0m, 1_000m), Record(2026, 3, 1, 1_010m, 0m) }; // 9 days of money

        Assert.Null(Returns.Pooled([[Record(2026, 1, 1, noted, 0m)], young]).Xirr);
    }

    [Fact]
    public void The_thirty_days_run_to_the_last_day_the_money_was_still_in()
    {
        // Noted 10 days in, and again 59 days in: the money was still in on the second.
        Assert.NotNull(Returns.Of([Record(2026, 1, 1, 0m, 1_000m), Record(2026, 1, 11, 1_005m, 0m), Record(2026, 3, 1, 1_020m, 0m)]).Xirr);
    }

    [Fact]
    public void A_value_from_nowhere_that_stays_has_no_rate()
    {
        // Nothing was put in, though the account held a value for a year.
        Assert.Null(Returns.Of([Record(2025, 1, 1, 0m, 0m), Record(2025, 6, 1, 100m, 0m), Record(2026, 1, 1, 110m, 0m)]).Xirr);
    }

    [Fact]
    public void The_thirty_days_start_with_money_in_not_a_withdrawal()
    {
        // A value from nowhere, half taken out on 11 January; the money goes in on 5 February: 10 days of money.
        var figures = Returns.Of([
            Record(2026, 1, 1, 0m, 0m),
            Record(2026, 1, 11, 100m, -50m),
            Record(2026, 2, 5, 50m, 1_000m),
            Record(2026, 2, 15, 1_070m, 0m),
        ]);

        Assert.Null(figures.Xirr);
    }

    [Fact]
    public void Its_arguments_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => Returns.Of(null!));
        Assert.Throws<ArgumentNullException>(() => Returns.Pooled(null!));
        Assert.Throws<ArgumentNullException>(() => Returns.Pooled([null!]));
        Assert.Throws<ArgumentNullException>(() => Returns.RecentXirr(null!));
        Assert.Throws<ArgumentNullException>(() => Returns.TwelveMonthsXirr(null!));
    }

    [Fact]
    public void Over_the_last_six_months_each_account_starts_from_its_value_then()
    {
        // From the value noted on 1 July (1,040) to the latest (1,100) on 1 January: 184 days.
        var account = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m) };

        Assert.Equal(0.11769m, Returns.RecentXirr([account]));
    }

    [Fact]
    public void Over_the_last_twelve_months_each_account_starts_from_its_value_a_year_before()
    {
        // The latest record is 1 January 2026: a year before, it was worth 1,200; the six months' starts from 1,250.
        var account = new[] { Record(2024, 1, 1, 0m, 1_000m), Record(2025, 1, 1, 1_200m, 0m), Record(2025, 7, 1, 1_250m, 0m), Record(2026, 1, 1, 1_320m, 0m) };

        Assert.Equal(0.1m, Returns.TwelveMonthsXirr([account])); // 1,200 to 1,320 in 365 days
        Assert.NotEqual(Returns.RecentXirr([account]), Returns.TwelveMonthsXirr([account]));
    }

    [Fact]
    public void Over_the_last_twelve_months_there_is_no_rate_for_an_account_a_day_short_of_a_year()
    {
        var account = new[] { Record(2025, 1, 2, 0m, 1_000m), Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m) };

        Assert.Null(Returns.TwelveMonthsXirr([account]));
        Assert.NotNull(Returns.RecentXirr([account]));
    }

    [Fact]
    public void Over_the_last_months_an_account_starts_from_its_latest_record_on_or_before_then()
    {
        // Six months before 1 January is 1 July: the record of 15 June is the account's start, with its value after.
        var account = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 6, 15, 1_000m, 40m), Record(2026, 1, 1, 1_100m, 0m) };
        var fromThen = Returns.Of([Record(2025, 6, 15, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m)]);

        Assert.Equal(fromThen.Xirr, Returns.RecentXirr([account]));
    }

    [Fact]
    public void Over_the_last_months_an_account_younger_than_the_window_joins_from_its_start()
    {
        var older = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m) };
        var younger = new[] { Record(2025, 10, 1, 0m, 500m), Record(2026, 1, 1, 510m, 0m) };
        var expected = Returns.Pooled([[Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m)], younger]);

        Assert.Equal(expected.Xirr, Returns.RecentXirr([older, younger]));
    }

    [Fact]
    public void Over_the_last_months_the_window_ends_at_the_latest_record_of_any_account()
    {
        // The latest record is 1 January, so the window starts on 1 July, for the account noted last in September too.
        var current = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m) };
        var stale = new[] { Record(2025, 1, 1, 0m, 500m), Record(2025, 3, 1, 505m, 0m), Record(2025, 7, 1, 520m, 0m), Record(2025, 9, 1, 530m, 0m) };
        var expected = Returns.Pooled([
            [Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m)],
            [Record(2025, 7, 1, 520m, 0m), Record(2025, 9, 1, 530m, 0m)],
        ]);

        Assert.Equal(expected.Xirr, Returns.RecentXirr([current, stale]));
    }

    [Fact]
    public void Over_the_last_months_an_account_that_starts_on_the_window_s_first_day_goes_back_that_far()
    {
        var account = new[] { Record(2025, 7, 1, 0m, 1_000m), Record(2026, 1, 1, 1_060m, 0m) };

        Assert.Equal(Returns.Of(account).Xirr, Returns.RecentXirr([account]));
    }

    [Fact]
    public void Over_the_last_months_an_account_with_no_records_changes_nothing()
    {
        var account = new[] { Record(2025, 1, 1, 0m, 1_000m), Record(2025, 7, 1, 1_040m, 0m), Record(2026, 1, 1, 1_100m, 0m) };

        Assert.Equal(Returns.RecentXirr([account]), Returns.RecentXirr([[], account]));
    }

    [Fact]
    public void Over_the_last_months_an_account_that_goes_back_only_with_nothing_in_it_doesn_t_count()
    {
        // Noted empty since 2024; the money arrived in October: the 6-month rate would only repeat the one since then.
        var empty = new[] { Record(2024, 1, 1, 0m, 0m), Record(2026, 1, 1, 0m, 0m) };
        var recent = new[] { Record(2025, 10, 1, 0m, 1_000m), Record(2026, 1, 1, 1_030m, 0m) };

        Assert.Null(Returns.RecentXirr([empty, recent]));
    }

    [Fact]
    public void Over_the_last_months_a_closed_account_doesn_t_stretch_the_thirty_days()
    {
        // Last noted (with money) in 2024: in the window it is one day that cancels; the other has 10 days of money.
        var closed = new[] { Record(2024, 1, 1, 0m, 2_000m), Record(2024, 6, 1, 2_100m, 0m) };
        var young = new[] { Record(2026, 1, 1, 0m, 1_000m), Record(2026, 1, 11, 1_010m, 0m) };

        Assert.Null(Returns.RecentXirr([closed, young]));
    }

    [Fact]
    public void Over_the_last_months_there_is_no_rate_when_no_account_goes_back_that_far()
    {
        // It would only repeat the rate since the start.
        var account = new[] { Record(2025, 9, 1, 0m, 1_000m), Record(2026, 1, 1, 1_030m, 0m) };

        Assert.Null(Returns.RecentXirr([account]));
        Assert.Null(Returns.RecentXirr([[]]));
    }

    // ---- Month by month (#180, «Inversiones»' chart)

    [Fact]
    public void Month_by_month_what_was_put_in_and_the_value_add_up_at_each_month_s_end()
    {
        // One opened with 1.000 in January and topped up in March; another opened with 400 already in it in February.
        var first = new[] { Record(2026, 1, 10, 0m, 1_000m), Record(2026, 3, 5, 1_050m, 200m) };
        var second = new[] { Record(2026, 2, 20, 400m, 0m), Record(2026, 3, 31, 420m, 0m) };

        var months = Returns.ByMonth([first, second], new DateOnly(2026, 4, 1));

        Assert.Equal(
            [
                new InvestedMonth(new(2026, 1, 1), 1_000m, 1_000m),
                new InvestedMonth(new(2026, 2, 1), 1_400m, 1_400m), // an opening value counts as put in
                new InvestedMonth(new(2026, 3, 1), 1_600m, 1_670m), // a record on the month's last day counts in it
                new InvestedMonth(new(2026, 4, 1), 1_600m, 1_670m), // nothing noted: the latest values stand
            ],
            months);
        Assert.Equal((Returns.Pooled([first, second]).PutIn, Returns.Pooled([first, second]).Value), (months[^1].PutIn, months[^1].Value));
    }

    [Fact]
    public void Month_by_month_a_withdrawal_takes_from_what_was_put_in_and_records_count_by_date()
    {
        var account = new[] { Record(2026, 2, 1, 1_100m, -300m), Record(2026, 1, 1, 0m, 1_000m) };

        Assert.Equal(
            [new InvestedMonth(new(2026, 1, 1), 1_000m, 1_000m), new InvestedMonth(new(2026, 2, 1), 700m, 800m)],
            Returns.ByMonth([account], new DateOnly(2026, 2, 1)));
    }

    [Fact]
    public void Month_by_month_there_are_no_months_without_records()
    {
        Assert.Empty(Returns.ByMonth([], new DateOnly(2026, 5, 1)));
        Assert.Empty(Returns.ByMonth([[]], new DateOnly(2026, 5, 1)));
    }

    // ---- Record by record (#180, an account's page)

    [Fact]
    public void Each_record_has_what_the_account_had_earned_by_then()
    {
        var records = new[] { Record(2025, 6, 1, 1_020m, 500m), Record(2025, 1, 1, 0m, 1_000m), Record(2026, 1, 1, 1_650m, 0m) };

        var byRecord = Returns.ByRecord(records);

        Assert.Equal([0m, 20m, 150m], byRecord.Select(r => r.ToDate.Gain)); // in date order
        Assert.Equal([1_000m, 1_500m, 1_500m], byRecord.Select(r => r.ToDate.PutIn));
        Assert.Equal((null, Returns.Of(records[..2]).Xirr, Returns.Of(records).Xirr), (byRecord[0].ToDate.Xirr, byRecord[1].ToDate.Xirr, byRecord[2].ToDate.Xirr)); // none on the first day
        Assert.NotNull(byRecord[2].ToDate.Xirr);
    }

    [Fact]
    public void Each_record_s_change_is_since_the_one_before_without_the_contribution()
    {
        // The first left 1,000: it gained 20 before the 480 went in. From the 1,500 then, it lost 30, before 200 came out.
        var records = new[] { Record(2025, 6, 1, 1_020m, 480m), Record(2025, 1, 1, 400m, 600m), Record(2026, 1, 1, 1_470m, -200m) };

        var byRecord = Returns.ByRecord(records);

        Assert.Equal([null, 20m, -30m], byRecord.Select(r => r.Change)); // in date order
        Assert.Equal([null, 0.02m, -0.02m], byRecord.Select(r => r.ChangeShare));
    }

    [Fact]
    public void A_change_from_nothing_has_no_share()
    {
        var emptied = new[] { Record(2025, 1, 1, 1_000m, -1_000m), Record(2025, 2, 1, 15m, 0m) };

        var last = Returns.ByRecord(emptied)[^1];

        Assert.Equal((15m, null), (last.Change, last.ChangeShare));
    }

    [Fact]
    public void Record_by_record_the_records_are_checked_and_none_is_nothing()
    {
        Assert.Empty(Returns.ByRecord([]));
        Assert.Throws<ArgumentException>(() => Returns.ByRecord([Record(2026, 1, 1, 0m, 1m), Record(2026, 1, 1, 1m, 0m)]));
    }
}
