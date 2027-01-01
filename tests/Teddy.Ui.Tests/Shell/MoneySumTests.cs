using System.Globalization;
using Teddy.Domain.Refusals;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>#224: easy math typed in an amount field.</summary>
// Amounts are made up (D12).
public class MoneySumTests
{
    private static decimal? Number(string? value) => value is null ? null : decimal.Parse(value, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("45000+12500", "45.000 + 12.500", "57500")]
    [InlineData("45.000 − 12.500", "45.000 − 12.500", "32500")]
    [InlineData("45000-12500", "45.000 − 12.500", "32500")]                    // a keyboard's minus
    [InlineData("12500*2", "12.500 × 2", "25000")]
    [InlineData("12500/2", "12.500 ÷ 2", "6250")]
    [InlineData("45000+12500*2", "45.000 + 12.500 × 2", "70000")]              // × and ÷ first
    [InlineData("100-20/2-5*4", "100 − 20 ÷ 2 − 5 × 4", "70")]
    [InlineData("10-4-3", "10 − 4 − 3", "3")]                                  // from left to right
    [InlineData("24/4/2", "24 ÷ 4 ÷ 2", "3")]
    [InlineData("3-5", "3 − 5", "-2")]                                         // below 0: the form's rule refuses it
    public void A_sum_is_kept_tidy_with_its_result(string typed, string shown, string value) =>
        Assert.Equal((shown, Number(value), true), MoneySum.Tidy(typed));

    [Theory]
    [InlineData("100000/3", "33333")]
    [InlineData("200000/3", "66667")]
    [InlineData("5/2", "3")]                                                   // half a peso: away from zero
    [InlineData("3-5,5", "-3")]
    [InlineData("100/3*3", "100")]                                             // rounded once, at the end
    [InlineData("1250,50+2", "1253")]
    public void A_result_is_rounded_to_the_peso(string typed, string value) =>
        Assert.Equal(Number(value), MoneySum.Tidy(typed).Value);

    [Theory]
    [InlineData("1250,5", "1.250,5", "1250.5", false)]                         // an amount alone keeps its centavos
    [InlineData("1250,5+", "1.250,5 +", "1250.5", true)]                       // and while the next one is waited for
    [InlineData("1250,5 + ", "1.250,5 +", "1250.5", true)]
    [InlineData("10+5*", "10 + 5 ×", "15", true)]
    [InlineData("10+*5", "10 × 5", "50", true)]                                // of two in a row, the last stays
    [InlineData("10/0", "10 ÷ 0", "10", true)]                                 // on its way to 0,5
    [InlineData("10/0,5", "10 ÷ 0,5", "20", true)]
    [InlineData("+5", "5", "5", false)]                                        // nothing before it: dropped
    [InlineData("*", "", null, false)]
    [InlineData("-1250", "1.250", "1250", false)]                              // no sign here
    [InlineData("€ 5+3", "5 + 3", "8", true)]                                  // pasted with what isn't math
    [InlineData(null, "", null, false)]
    public void An_operator_waits_for_its_amounts(string? typed, string shown, string? value, bool isSum) =>
        Assert.Equal((shown, Number(value), isSum), MoneySum.Tidy(typed));

    [Theory]
    [InlineData("-1250000", "-1.250.000", "-1250000", false)]
    [InlineData(" −5,5", "-5,5", "-5.5", false)]                               // the minus sign too, after spaces
    [InlineData("-", "-", null, false)]                                        // just begun
    [InlineData("$ -1.250", "-1.250", "-1250", false)]                         // pasted
    [InlineData("--5", "-5", "-5", false)]
    [InlineData("1250", "1.250", "1250", false)]
    [InlineData("-5000+3000", "-5.000 + 3.000", "-2000", true)]
    [InlineData("-5*3", "-5 × 3", "-15", true)]
    [InlineData("5-", "5 −", "5", true)]                                       // after an amount it subtracts
    [InlineData("5-8", "5 − 8", "-3", true)]
    public void In_a_field_that_takes_a_sign_a_minus_in_front_is_the_sign(string typed, string shown, string? value, bool isSum) =>
        Assert.Equal((shown, Number(value), isSum), MoneySum.Tidy(typed, withSign: true));

    [Theory]
    [InlineData("1-20.000", "-20.000", "-120.000", "-120000")]
    [InlineData("5-", "-", "-5", "-5")]
    [InlineData("1-5 + 3", "-5 + 3", "-15 + 3", "-12")]
    [InlineData("10-5", "-5", "10 − 5", "5")]                                 // pasted over it: a sum
    public void A_digit_typed_in_front_of_the_sign_leaves_it_in_front(string typed, string before, string shown, string value)
    {
        var (text, amount, _) = MoneySum.Tidy(typed, withSign: true, before);

        Assert.Equal((shown, Number(value)), (text, amount));
    }

    [Theory]
    [InlineData("45.000× + 12.500", "45.000 × 12.500")]                        // the caret before the operator
    [InlineData("45.000 ×+ 12.500", "45.000 × 12.500")]
    [InlineData("45.000 +× 12.500", "45.000 × 12.500")]                        // and after it
    [InlineData("45.000 + 1×2.500", "45.000 + 1 × 2.500")]                     // none beside it: one more
    public void An_operator_typed_beside_another_takes_its_place(string typed, string shown) =>
        Assert.Equal(shown, MoneySum.Tidy(typed, before: "45.000 + 12.500").Text);

    [Theory]
    [InlineData("45.000 +  × 2", "45.000 + 1 × 2", "45.000 + × 2", "45000")]   // what it is multiplied by doesn't count
    [InlineData("45.000 +  ÷ 2 − 5", "45.000 + 1 ÷ 2 − 5", "45.000 + ÷ 2 − 5", "44995")]
    [InlineData("45.000 +  − 5", "45.000 + 1 − 5", "45.000 + − 5", "44995")]
    [InlineData("45.000 ×  × 2", "45.000 × 1 × 2", "45.000 × × 2", "45000")]
    [InlineData(" + 12.500", "4 + 12.500", "+ 12.500", "12500")]               // the first one
    [InlineData(" × 2 + 5", "4 × 2 + 5", "× 2 + 5", "5")]
    [InlineData(" × 2", "4 × 2", "× 2", null)]
    [InlineData("45.000 +1 × 2", "45.000 + × 2", "45.000 + 1 × 2", "45002")]   // another is typed in its place
    [InlineData("1+ 12.500", "+ 12.500", "1 + 12.500", "12501")]
    [InlineData("45.000 + × 23", "45.000 + × 2", "45.000 + × 23", "45000")]    // it waits while the rest is typed
    [InlineData("45.000  × 2", "45.000 + × 2", "45.000 × 2", "90000")]         // the operator deleted too
    [InlineData("45.000 +− × 2", "45.000 + × 2", "45.000 − 2", "44998")]       // or one typed there
    [InlineData("×+ 12.500", "+ 12.500", "× 12.500", null)]
    [InlineData("−+ 12.500", "+ 12.500", "− 12.500", "-12500")]
    public void A_deleted_amount_leaves_its_place_empty_between_its_operators(string typed, string before, string shown, string? value) =>
        Assert.Equal((shown, Number(value), true), MoneySum.Tidy(typed, before: before));

    [Theory]
    [InlineData("- − 8", "-5 − 8", "- − 8", "-8")]                             // the sign stays
    [InlineData("-3 − 8", "- − 8", "-3 − 8", "-11")]
    [InlineData(" − 8", "5 − 8", "− 8", "-8")]                                 // none: the minus is the operator
    [InlineData("3− 8", "− 8", "3 − 8", "-5")]
    public void A_deleted_first_amount_leaves_the_sign_and_the_minus_after_it_apart(string typed, string before, string shown, string value) =>
        Assert.Equal((shown, Number(value), true), MoneySum.Tidy(typed, withSign: true, before));

    [Fact]
    public void A_long_text_pasted_by_mistake_is_read_at_once()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.Null(MoneySum.Tidy(string.Concat(Enumerable.Repeat("texto - ", 100_000))).Value);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5)); // milliseconds; minutes when each character copied the rest
    }

    [Theory]
    [InlineData("9999999999999*9999999999999")]
    [InlineData("9999999999999*9999999999999*9999999999999")]                  // past what a decimal holds
    public void A_result_too_large_to_hold_is_no_valid_amount_and_can_be_added_to(string typed)
    {
        var value = MoneySum.Tidy(typed).Value!.Value;

        Assert.False(Amounts.IsValid(value));
        Assert.False(Amounts.IsValid(value - Amounts.Largest));
    }
}
