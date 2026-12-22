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
}
