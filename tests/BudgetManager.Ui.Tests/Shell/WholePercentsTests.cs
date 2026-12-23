using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

// Amounts are made up (D12).
public class WholePercentsTests
{
    [Theory]
    [InlineData(new[] { 1_990_000.0, 10_000.0 }, new[] { 100, 0 })]         // 99,5 and 0,5: they read «> 99 %» and «< 1 %» (Text)
    [InlineData(new[] { 1.0, 1.0, 1.0 }, new[] { 34, 33, 33 })]             // three alike: the earlier one gets the point left
    [InlineData(new[] { 505_000.0, 495_000.0 }, new[] { 51, 49 })]          // not 51 % and 50 %: on a tie the larger share gets the point
    [InlineData(new[] { 495_000.0, 505_000.0 }, new[] { 49, 51 })]
    [InlineData(new[] { 4_500_000.0, 3_900_000.0, 120_000.5 }, new[] { 53, 46, 1 })]
    [InlineData(new[] { 999_000.0, 1_000.0 }, new[] { 100, 0 })]            // they read «> 99 %» and «< 1 %» (Text)
    [InlineData(new[] { 5.0 }, new[] { 100 })]
    public void Shares_add_up_to_exactly_100(double[] amounts, int[] percents)
    {
        var shares = WholePercents.Of([.. amounts.Select(a => (decimal)a)]);

        Assert.Equal(percents, shares);
        Assert.Equal(100, shares.Sum());
    }

    [Fact]
    public void Nothing_to_share_is_none_of_it()
    {
        Assert.Equal([0, 0], WholePercents.Of([0m, 0m]));
        Assert.Empty(WholePercents.Of([]));
        Assert.Equal("amounts", Assert.Throws<ArgumentNullException>(() => WholePercents.Of(null!)).ParamName);
    }

    [Theory]
    [InlineData(35, 35.0, "35 %")]
    [InlineData(0, 0.1, "< 1 %")]       // above 0: never «0 %»
    [InlineData(0, 0.0, "0 %")]
    [InlineData(100, 99.9, "> 99 %")]   // beside others: never «100 %»
    [InlineData(100, 100.0, "100 %")]   // the whole
    public void Only_a_sole_share_reads_100_and_only_none_reads_0(int percent, double amount, string text) =>
        Assert.Equal(text, WholePercents.Text(percent, (decimal)amount, 100m).Replace('\u00A0', ' '));
}
