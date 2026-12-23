using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Categories;

public class CategoryColorsTests
{
    [Fact]
    public void The_palette_has_the_designs_fourteen_colours_once_each_in_upper_case()
    {
        Assert.Equal(14, CategoryColors.Palette.Distinct(StringComparer.Ordinal).Count());
        Assert.All(CategoryColors.Palette, c => Assert.Matches("^#[0-9A-F]{6}$", c)); // as the database's check wants
        Assert.Equal("#5BD46A", CategoryColors.Palette[0]);
        Assert.Equal("#FF7FA8", CategoryColors.Palette[^1]);
    }

    [Theory]
    [InlineData("#5BD46A", "#5BD46A")]
    [InlineData("#5bd46a", "#5BD46A")] // any case, stored in upper case
    [InlineData("#FF7FA8", "#FF7FA8")]
    public void A_palette_colour_is_kept(string asked, string stored) =>
        Assert.Equal(stored, CategoryColors.Valid(asked, "color"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#000000")] // a colour, but not the palette's
    [InlineData("5BD46A")]
    [InlineData("#5BD46A ")]
    [InlineData("verde")]
    public void Any_other_colour_is_refused_naming_its_field(string? asked)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => CategoryColors.Valid(asked, "color"));

        Assert.Equal("color", refusal.Field);
        Assert.StartsWith("A category's colour is one of #5BD46A, #8FA3B8,", refusal.Message, StringComparison.Ordinal);
        Assert.EndsWith(", #FF7FA8.", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_category_takes_the_first_colour_no_category_has()
    {
        Assert.Equal("#5BD46A", CategoryColors.FirstFree([]));
        Assert.Equal("#8FA3B8", CategoryColors.FirstFree(["#5BD46A"]));
        Assert.Equal("#5BD46A", CategoryColors.FirstFree(["#8FA3B8", "#A6EBAE"])); // a gap left by one archived
        Assert.Equal("#8FA3B8", CategoryColors.FirstFree(["#5BD46A", "#5BD46A"])); // two may share one
        Assert.Equal("used", Assert.Throws<ArgumentNullException>(() => CategoryColors.FirstFree(null!)).ParamName);
    }

    [Fact]
    public void With_every_colour_taken_the_palette_starts_again_in_order()
    {
        List<string> used = [.. CategoryColors.Palette];

        Assert.Equal(CategoryColors.Palette[0], CategoryColors.FirstFree(used)); // the 15th category
        used.Add(CategoryColors.Palette[0]);
        Assert.Equal(CategoryColors.Palette[1], CategoryColors.FirstFree(used)); // the 16th
    }

    [Fact]
    public void A_category_is_offered_the_colours_no_other_has_and_its_own()
    {
        Assert.Equal(CategoryColors.Palette, CategoryColors.Offered([], own: null));
        Assert.Equal([.. CategoryColors.Palette.Skip(2)], CategoryColors.Offered(["#5BD46A", "#8FA3B8"], own: null));
        Assert.Equal(["#5BD46A", .. CategoryColors.Palette.Skip(2)], CategoryColors.Offered(["#5BD46A", "#8FA3B8"], own: "#5BD46A")); // its own counts as free
        Assert.Equal("used", Assert.Throws<ArgumentNullException>(() => CategoryColors.Offered(null!, null)).ParamName);
    }

    [Fact]
    public void When_none_is_free_but_its_own_the_whole_palette_is_offered_again()
    {
        List<string> all = [.. CategoryColors.Palette];
        Assert.Equal(CategoryColors.Palette, CategoryColors.Offered(all, own: null)); // a new one, all taken
        Assert.Equal(CategoryColors.Palette, CategoryColors.Offered(all, own: "#5BD46A")); // the one suggested, all taken: not that one alone
        Assert.Equal(CategoryColors.Palette, CategoryColors.Offered([.. all.Skip(1)], own: "#5BD46A")); // editing: the 13 others taken
        Assert.Equal(["#5BD46A", "#8FA3B8"], CategoryColors.Offered([.. all.Skip(2)], own: "#5BD46A")); // one free besides its own: those two
    }
}
