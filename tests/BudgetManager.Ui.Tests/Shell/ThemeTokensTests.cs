using System.Text.RegularExpressions;
using BudgetManager.Ui.Shell;
using MudBlazor;
using MudBlazor.Utilities;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// budget.css and the theme write each colour once between them (D28, #91): its tokens read MudBlazor's variables,
/// which the theme provider writes, except the few the page needs before the app starts, which repeat the theme's.
/// </summary>
public sealed partial class ThemeTokensTests : UiTestContext
{
    private static readonly string Styles = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Theme", "budget.css"));

    [Fact]
    public void Every_MudBlazor_variable_the_tokens_read_is_written_by_the_theme_provider()
    {
        var written = ThemeStyle();
        var read = MudVariable().Matches(Styles).Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.NotEmpty(read);
        Assert.All(read, name => Assert.Contains($"{name}:", written, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("--bg-page", nameof(Palette.Background))]
    [InlineData("--bg-track", nameof(Palette.ActionDisabledBackground))]
    [InlineData("--text-muted", nameof(Palette.TextSecondary))]
    [InlineData("--primary", nameof(Palette.Primary))]
    public void The_tokens_needed_before_the_app_starts_repeat_the_theme_s_colours(string token, string property)
    {
        var palette = Render<Routes>().FindComponent<MudThemeProvider>().Instance.Theme!.PaletteDark;
        var match = Regex.Match(Styles, $@"^\s*{Regex.Escape(token)}:\s*(#[0-9A-Fa-f]{{6}});", RegexOptions.Multiline);

        Assert.True(match.Success, $"{token} has its own value in budget.css");
        var themes = (MudColor)typeof(PaletteDark).GetProperty(property)!.GetValue(palette)!;
        Assert.Equal(new MudColor(match.Groups[1].Value).Value, themes.Value);
    }

    // The theme provider's style element: the variables MudBlazor's stylesheet and budget.css read.
    private string ThemeStyle() =>
        string.Concat(Render<Routes>().FindAll("style").Select(e => e.TextContent));

    [GeneratedRegex(@"var\((--mud-[a-z0-9-]+)\)")]
    private static partial Regex MudVariable();
}
