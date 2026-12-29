using BudgetManager.Domain.Accounts;
using BudgetManager.Ui.Wealth;

namespace BudgetManager.Ui.Tests.Wealth;

public class AccountLabelsTests
{
    [Fact]
    public void Every_kind_has_a_spanish_name_is_offered_once_and_an_unknown_one_fails_loudly()
    {
        Assert.All(Enum.GetValues<AccountKind>(), k => Assert.False(string.IsNullOrWhiteSpace(AccountLabels.Kind(k))));
        Assert.Equal(Enum.GetValues<AccountKind>().Order(), AccountLabels.Offered.Order());
        Assert.Throws<ArgumentOutOfRangeException>(() => AccountLabels.Kind((AccountKind)99));
    }
}
