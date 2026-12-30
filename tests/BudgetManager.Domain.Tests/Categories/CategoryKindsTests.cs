using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Tests.Categories;

public class CategoryKindsTests
{
    [Theory]
    [InlineData(CategoryKind.Savings, true)]
    [InlineData(CategoryKind.Spending, false)]
    [InlineData(CategoryKind.Fund, false)]
    public void Only_a_savings_category_s_rubros_feed_an_account(CategoryKind kind, bool feeds)
    {
        Assert.Equal(feeds, CategoryKinds.FeedsAccounts(kind));
    }
}
