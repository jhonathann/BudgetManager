using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

// All amounts are made up (decision D12).
public class FormatsTests
{
    [Theory]
    [InlineData("150000", "$ 150.000")]
    [InlineData("1250.5", "$ 1.250,50")]   // cents only when there are some
    [InlineData("-20000.5", "-$ 20.000,50")]
    [InlineData("0", "$ 0")]
    public void Pesos_read_the_Colombian_way(string amount, string shown) =>
        Assert.Equal(shown, Formats.Money(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)).Replace('\u00A0', ' '));
}
