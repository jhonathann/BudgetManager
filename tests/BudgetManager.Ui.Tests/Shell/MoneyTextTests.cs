using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

// Amounts are made up (D12).
public class MoneyTextTests
{
    [Theory]
    [InlineData(null, "", null)]
    [InlineData("", "", null)]
    [InlineData(",", "0,", "0")]
    [InlineData("1,2", "1,2", "1.2")]
    [InlineData("1", "1", "1")]
    [InlineData("1250000", "1.250.000", "1250000")]            // the dots come as the digits do
    [InlineData("1.250.000", "1.250.000", "1250000")]
    [InlineData("1250,5", "1.250,5", "1250.5")]
    [InlineData("1250,505", "1.250,50", "1250.50")]            // at most two digits after the comma
    [InlineData("1250,", "1.250,", "1250")]                    // a comma just typed stays, waiting for cents
    [InlineData("12,3,4", "12,34", "12.34")]                   // one comma: later ones are dropped
    [InlineData("1250.5", "12.505", "12505")]                  // a typed dot is a thousands separator
    [InlineData("$ 1a2b3", "123", "123")]                      // anything else is dropped
    [InlineData("007", "7", "7")]
    [InlineData("0", "0", "0")]
    [InlineData(",5", "0,5", "0.5")]
    [InlineData("00", "0", "0")]
    [InlineData("12345678901234", "1.234.567.890.123", "1234567890123")]   // past 13 whole digits, more are ignored
    [InlineData("1234567890123456789012345678901234567890", "1.234.567.890.123", "1234567890123")] // pasted: no overflow
    [InlineData("0000000000000000001234", "1.234", "1234")]                // zeros in front don't count
    [InlineData("12345678901234,5", "1.234.567.890.123,5", "1234567890123.5")]
    public void An_amount_is_kept_tidy_as_it_is_typed(string? typed, string shown, string? value)
    {
        var (text, amount) = MoneyText.Tidy(typed);

        Assert.Equal(shown, text);
        Assert.Equal(value is null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), amount);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("1250000", "1.250.000")]
    [InlineData("-5000.5", "5.000,5")]
    [InlineData("85000.25", "85.000,25")]
    public void An_amount_starts_as_it_would_be_typed(string? amount, string shown) =>
        Assert.Equal(shown, MoneyText.Of(amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("-1250000", "-1.250.000", "-1250000")]
    [InlineData(" −5,5", "-5,5", "-5.5")]                  // the minus sign too, after spaces
    [InlineData("-", "-", null)]                           // just begun
    [InlineData("5-", "-5", "-5")]                         // a minus after the digits is the sign too
    [InlineData("1-20.000", "-120.000", "-120000")]        // a digit typed in front of "-20.000" keeps it negative
    [InlineData("$ -1.250", "-1.250", "-1250")]            // pasted: any minus is the sign
    [InlineData("--5", "-5", "-5")]
    [InlineData("1250", "1.250", "1250")]
    [InlineData(null, "", null)]
    public void A_field_that_takes_a_sign_is_negative_with_a_minus_anywhere(string? typed, string shown, string? value)
    {
        var (text, amount) = MoneyText.Tidy(typed, withSign: true);

        Assert.Equal(shown, text);
        Assert.Equal(value is null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), amount);
    }

    [Fact]
    public void A_field_without_a_sign_drops_it_and_one_with_it_starts_negative()
    {
        Assert.Equal(("5", 5m), MoneyText.Tidy("-5", withSign: false));
        Assert.Equal("-5.000,5", MoneyText.Of(-5000.5m, withSign: true));
        Assert.Equal("5.000,5", MoneyText.Of(-5000.5m, withSign: false));
        Assert.Equal("5.000,5", MoneyText.Of(5000.5m, withSign: true));
        Assert.Equal("", MoneyText.Of(null, withSign: true));
    }
}
