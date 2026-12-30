using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Refusals;

public class DatesTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);

    /// <summary>19 December, 11 p.m. in Bogotá: already the 20th in UTC, still the 19th for the family.</summary>
    private static readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider FamilyClock = new(new DateTimeOffset(2026, 12, 20, 4, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData("2000-01-01")] // the earliest
    [InlineData("2026-12-19")]
    [InlineData("2027-12-19")] // a year after today, the latest
    public void A_plausible_date_is_kept(string typed)
    {
        var date = DateOnly.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(Dates.IsValid(date, Today));
        Assert.Equal(date, Dates.Valid(date, Today, "receivedOn"));
    }

    [Theory]
    [InlineData("1999-12-31")]
    [InlineData("2027-12-20")]
    [InlineData("2062-12-15")] // a typo for 2026
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    public void Anything_else_is_refused_at_its_field(string typed)
    {
        var date = DateOnly.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(Dates.IsValid(date, Today));
        var refusal = Assert.Throws<InvalidValueException>(() => Dates.Valid(date, Today, "receivedOn"));
        Assert.Equal(("receivedOn", "A date from 2000-01-01 to a year after today (2027-12-19)."), (refusal.Field, refusal.Message));
    }

    [Theory]
    [InlineData("2000-01-01")]
    [InlineData("2026-12-19")] // today
    public void A_date_that_has_happened_is_kept(string typed)
    {
        var date = DateOnly.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(date, Dates.ValidUntilToday(date, FamilyClock, "recordedOn"));
    }

    [Theory]
    [InlineData("1999-12-31")]
    [InlineData("2026-12-20")] // tomorrow
    public void A_date_before_2000_or_after_today_is_refused_for_what_has_happened(string typed)
    {
        var date = DateOnly.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = Assert.Throws<InvalidValueException>(() => Dates.ValidUntilToday(date, FamilyClock, "recordedOn"));

        Assert.Equal(("recordedOn", "A date from 2000-01-01 to today (2026-12-19)."), (refusal.Field, refusal.Message));
    }

    [Theory]
    [InlineData("2026-12-29T04:59:59Z", "2026-12-28")] // 11:59 p.m. in Bogotá
    [InlineData("2026-12-29T05:00:00Z", "2026-12-29")] // midnight there
    public void The_family_s_date_is_bogota_s_utc_minus_5(string utc, string family)
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(DateOnly.Parse(family, System.Globalization.CultureInfo.InvariantCulture), Dates.FamilyToday(time));
    }

    [Fact]
    public void The_family_s_date_needs_a_clock() => Assert.Throws<ArgumentNullException>(() => Dates.FamilyToday(null!));

    [Fact]
    public void The_latest_date_follows_today() => Assert.Equal(new DateOnly(2027, 12, 19), Dates.Latest(Today));

    [Fact]
    public void Today_is_the_UTC_date()
    {
        // 03:00 UTC on 20 December is still the 19th in Bogotá: the server's day is the later one.
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Bogotá", TimeSpan.FromHours(-5), "Bogotá", "Bogotá"));

        Assert.Equal(new DateOnly(2026, 12, 20), Dates.Today(clock));
        Assert.Throws<ArgumentNullException>(() => Dates.Today(null!));
    }

    [Theory]
    [InlineData(1999, false)]
    [InlineData(2000, true)]
    [InlineData(2027, true)]  // a year from today
    [InlineData(2028, false)]
    public void A_year_entries_may_have_runs_from_2000_to_a_year_from_today(int year, bool valid) =>
        Assert.Equal(valid, Dates.IsValidYear(year, Today));

    [Theory]
    [InlineData(2000, 1, 1, true)]
    [InlineData(1999, 12, 31, false)]
    [InlineData(2026, 12, 13, true)]
    [InlineData(2026, 12, 14, false)]
    public void A_day_until_today_is_one_from_the_earliest_to_today(int year, int month, int day, bool valid)
    {
        Assert.Equal(valid, Dates.IsUntilToday(new DateOnly(year, month, day), new DateOnly(2026, 12, 13)));
    }
}
