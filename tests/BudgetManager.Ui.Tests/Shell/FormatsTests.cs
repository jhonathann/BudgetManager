using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

// All amounts are made up (decision D12).
public class FormatsTests
{
    [Theory]
    [InlineData("150000", "$ 150.000")]
    [InlineData("1250.5", "$ 1.251")]     // whole pesos, half away from zero
    [InlineData("1250.49", "$ 1.250")]
    [InlineData("-20000.5", "-$ 20.001")]
    [InlineData("-0.12", "$ 0")]          // less than half a peso is no money either way
    [InlineData("0", "$ 0")]
    public void Pesos_read_the_Colombian_way_in_whole_pesos(string amount, string shown) =>
        Assert.Equal(shown, Formats.Money(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)).Replace('\u00A0', ' '));

    [Theory]
    [InlineData("150000", "$ 150.000")]
    [InlineData("1250.5", "$ 1.250,50")]   // cents only when there are some: what a form saves
    [InlineData("-20000.5", "-$ 20.000,50")]
    public void An_exact_amount_keeps_its_cents(string amount, string shown) =>
        Assert.Equal(shown, Formats.ExactMoney(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)).Replace('\u00A0', ' '));

    [Theory]
    [InlineData("0.35", "35 %")]
    [InlineData("0.3525", "35,25 %")]
    [InlineData("0", "0 %")]
    [InlineData("1", "100 %")]
    public void Shares_read_as_percentages(string share, string shown) =>
        Assert.Equal(shown, Formats.Percent(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture)).Replace('\u00A0', ' '));

    [Fact]
    public void A_month_within_a_sentence_is_lower_case() => Assert.Equal("noviembre de 2026", Formats.MonthInText(new(2026, 11, 1)));

    [Fact]
    public void Months_and_days_read_in_Spanish() =>
        Assert.Equal(("Diciembre de 2026", "Enero de 2027", "15 dic"), (Formats.Month(new(2026, 12, 1)), Formats.Month(new(2027, 1, 1)), Formats.Day(new(2026, 12, 15))));

    [Fact]
    public void Today_is_the_devices_date()
    {
        // 03:00 UTC on 14 December is still the 13th in Bogotá.
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Bogotá", TimeSpan.FromHours(-5), "Bogotá", "Bogotá"));

        Assert.Equal(new DateOnly(2026, 12, 13), new Formats(clock).Today());
    }

    [Theory]
    [InlineData(8_412_000, "8,41 M")]
    [InlineData(1_000_000, "1,00 M")]
    [InlineData(1_005_000, "1,01 M")] // half away from zero
    [InlineData(999_500, "1,00 M")]   // a thousand thousands: no «1.000 mil»
    [InlineData(999_600, "1,00 M")]   // rounds to a thousand thousands: a million
    [InlineData(999_499, "999 mil")]
    [InlineData(412_300, "412 mil")]
    [InlineData(1_500, "2 mil")]      // half away from zero
    [InlineData(999.6, "1 mil")]
    [InlineData(500, "500")]          // under a thousand, in pesos
    [InlineData(0.5, "1")]
    [InlineData(0.4, "0")]
    [InlineData(-1_250_500, "-1,25 M")]
    [InlineData(-50_000, "-50 mil")]
    [InlineData(-0.4, "0")]           // nothing to sign
    public void A_compact_amount_reads_in_millones_or_mil(double amount, string compact) =>
        Assert.Equal(compact, Formats.Compact((decimal)amount).Replace('\u00A0', ' '));

    [Theory]
    [InlineData(0, "$ 0")]
    [InlineData(500, "$ 500")]
    [InlineData(1_000, "$ 1 mil")]
    [InlineData(250_000, "$ 250 mil")]
    [InlineData(1_000_000, "$ 1 M")]
    [InlineData(1_005_000, "$ 1,005 M")]
    [InlineData(12_500_000, "$ 12,5 M")]
    [InlineData(1_500_000_000, "$ 1.500 M")]
    [InlineData(-2_000_000, "-$ 2 M")]
    public void An_axis_figure_is_as_short_as_it_can_be_written(int amount, string text) =>
        Assert.Equal(text, Formats.AxisMoney(amount).Replace('\u00A0', ' '));

    [Theory]
    [InlineData("0.089", "8,9 %")]
    [InlineData("0.08949", "8,9 %")]
    [InlineData("0.0895", "9,0 %")]      // half away from zero
    [InlineData("-0.032", "−3,2 %")]     // the typographic minus, as a change's
    [InlineData("-0.0004", "0,0 %")]     // the sign of the figure shown
    [InlineData("12.5", "1250,0 %")]
    [InlineData(null, "—")]
    public void A_rate_shows_to_one_decimal(string? rate, string shown)
    {
        Assert.Equal(shown, Formats.Rate(rate is null ? null : decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture)).Replace('\u00A0', ' '));
    }

    [Theory]
    [InlineData("0.124", "+12,4 %")]
    [InlineData("0", "0,0 %")]
    [InlineData("-0.05", "−5,0 %")]
    [InlineData("-0.0003", "0,0 %")]
    [InlineData("0.0003", "0,0 %")]
    public void A_gain_s_share_shows_with_its_sign(string share, string shown)
    {
        Assert.Equal(shown, Formats.SignedRate(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture)).Replace('\u00A0', ' '));
    }

    [Fact]
    public void A_date_reads_day_month_and_year()
    {
        Assert.Equal("05/03/2026", Formats.Date(new DateOnly(2026, 3, 5)));
    }
}
