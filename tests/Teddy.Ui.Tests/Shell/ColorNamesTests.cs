using Teddy.Domain.Categories;
using Teddy.Domain.Members;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

public class ColorNamesTests
{
    [Fact]
    public void Every_palette_colour_has_a_spanish_name_for_screen_readers()
    {
        Assert.All(CategoryColors.Palette, c => Assert.NotEqual("Color", ColorNames.Of(c)));
        Assert.Equal(14, CategoryColors.Palette.Select(ColorNames.Of).Distinct().Count());
        Assert.Equal("Verde", ColorNames.Of("#5bd46a"));
        Assert.Equal("Color", ColorNames.Of("#000000"));
    }

    [Fact]
    public void Every_member_colour_has_a_spanish_name_too() =>
        Assert.All(MemberColors.Palette, c => Assert.NotEqual("Color", ColorNames.Of(c)));
}
