using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Categories;

namespace BudgetManager.Ui.Tests.Categories;

public class CategoryLabelsTests
{
    [Fact]
    public void Every_kind_has_a_spanish_name_and_hint_and_an_unknown_one_fails_loudly()
    {
        Assert.All(Enum.GetValues<CategoryKind>(), k =>
        {
            Assert.False(string.IsNullOrWhiteSpace(CategoryLabels.Kind(k)));
            Assert.False(string.IsNullOrWhiteSpace(CategoryLabels.KindHint(k)));
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => CategoryLabels.Kind((CategoryKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => CategoryLabels.KindHint((CategoryKind)99));
    }
}
