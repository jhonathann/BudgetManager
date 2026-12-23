using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Members;

public class MemberColorsTests
{
    [Fact]
    public void The_palette_has_eight_colours_once_each_in_upper_case_the_designs_four_first()
    {
        Assert.Equal(8, MemberColors.Palette.Distinct(StringComparer.Ordinal).Count());
        Assert.All(MemberColors.Palette, c => Assert.Matches("^#[0-9A-F]{6}$", c)); // as the database's check wants
        Assert.Equal(["#5BD46A", "#B69CFF", "#7FB2FF", "#F5C451"], MemberColors.Palette.Take(4));
        Assert.Equal("#9CC3FF", MemberColors.Palette[^1]);
    }

    [Fact]
    public void The_household_has_a_colour_no_member_can_have()
    {
        Assert.Matches("^#[0-9A-F]{6}$", MemberColors.Household);
        Assert.DoesNotContain(MemberColors.Household, MemberColors.Palette);
        Assert.Throws<InvalidValueException>(() => MemberColors.Valid(MemberColors.Household, "color"));
    }

    [Theory]
    [InlineData("#B69CFF", "#B69CFF")]
    [InlineData("#b69cff", "#B69CFF")] // any case, stored in upper case
    public void A_palette_colour_is_kept(string asked, string stored) =>
        Assert.Equal(stored, MemberColors.Valid(asked, "color"));

    [Theory]
    [InlineData(null)]
    [InlineData("#8FA3B8")] // a category's colour, not a member's
    public void Any_other_colour_is_refused_naming_its_field(string? asked)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => MemberColors.Valid(asked, "color"));

        Assert.Equal("color", refusal.Field);
        Assert.Equal("A member's colour is one of #5BD46A, #B69CFF, #7FB2FF, #F5C451, #FF9F6B, #6FD6A8, #FF7FA8, #9CC3FF.", refusal.Message);
    }

    [Fact]
    public void A_new_member_takes_the_first_colour_no_active_member_has_and_the_ninth_starts_again()
    {
        Assert.Equal("#5BD46A", MemberColors.FirstFree([]));
        Assert.Equal("#7FB2FF", MemberColors.FirstFree(["#5BD46A", "#B69CFF"]));
        Assert.Equal("#5BD46A", MemberColors.FirstFree(["#B69CFF"])); // a gap left by one deactivated
        Assert.Equal(MemberColors.Palette[0], MemberColors.FirstFree([.. MemberColors.Palette]));
    }
}
