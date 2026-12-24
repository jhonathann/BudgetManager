using System.Text.RegularExpressions;
using BudgetManager.Ui.Shell;
using MudBlazor;
using MudBlazor.Utilities;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// budget.css and the theme write each colour once between them (D28, #91). Its tokens read MudBlazor's variables,
/// which the theme provider writes, except two kinds: the design's own colours, which the theme doesn't have, and the
/// seven the pages show before the app starts (css/app.css, host.css), which repeat the theme's.
/// </summary>
public sealed partial class ThemeTokensTests : UiTestContext
{
    // The tokens css/app.css needs before the app starts, and the theme colour each repeats.
    public static readonly TheoryData<string, string> BeforeStart = new()
    {
        { "--bg-page", nameof(MudBlazor.Palette.Background) },
        { "--bg-raised", nameof(MudBlazor.Palette.BackgroundGray) },
        { "--bg-track", nameof(MudBlazor.Palette.ActionDisabledBackground) },
        { "--text", nameof(MudBlazor.Palette.TextPrimary) },
        { "--text-muted", nameof(MudBlazor.Palette.TextSecondary) },
        { "--primary", nameof(MudBlazor.Palette.Primary) },
        { "--danger", nameof(MudBlazor.Palette.Error) },
    };

    private static readonly string Tokens = Stylesheet("budget.css");

    // What both apps' pages style before the app starts: the web app's css/app.css and the shared host.css.
    private static readonly string AppStyles = Stylesheet("app.css") + Stylesheet("host.css");

    [Fact]
    public void Every_MudBlazor_variable_the_stylesheets_read_is_written_by_the_theme_provider()
    {
        var written = string.Concat(Render<Routes>().FindAll("style").Select(e => e.TextContent));
        var read = MudVariable().Matches(Tokens + AppStyles).Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.NotEmpty(read);
        Assert.All(read, name => Assert.Contains($"{name}:", written, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(BeforeStart))]
    public void The_tokens_needed_before_the_app_starts_repeat_the_theme_s_colours(string token, string property)
    {
        Assert.True(OwnValues().TryGetValue(token, out var value), $"{token} has its own value in budget.css");
        Assert.Equal(value, Hex((MudColor)typeof(PaletteDark).GetProperty(property)!.GetValue(Theme())!));
    }

    [Fact]
    public void No_other_token_repeats_a_theme_colour()
    {
        var palette = Theme();
        var themes = typeof(PaletteDark).GetProperties().Where(p => p.PropertyType == typeof(MudColor))
            .GroupBy(p => Hex((MudColor)p.GetValue(palette)!)).ToDictionary(g => g.Key, g => g.First().Name);
        var allowed = BeforeStart.Select(row => row.Data.Item1).ToHashSet();

        var repeats = OwnValues().Where(t => !allowed.Contains(t.Key) && themes.ContainsKey(t.Value))
            .Select(t => $"{t.Key} = {themes[t.Value]}");

        Assert.Empty(repeats); // read it from MudBlazor's variable instead
    }

    [Fact]
    public void The_web_app_s_own_styles_read_only_tokens_that_exist_before_the_app_starts()
    {
        // The loading screen and the error bar show before MudBlazor writes its variables: a token that reads one of
        // them is empty then, unless the rule gives a fallback.
        var own = OwnValue().Matches(Tokens).Select(m => m.Groups[1].Value).ToHashSet();
        var read = TokenRead().Matches(AppStyles).Where(m => m.Groups[2].Value == ")").Select(m => m.Groups[1].Value).Distinct();

        Assert.All(read, token => Assert.Contains(token, own));
    }

    private Palette Theme() => Render<Routes>().FindComponent<MudThemeProvider>().Instance.Theme!.PaletteDark;

    // The tokens with a colour of their own (#RRGGBB), by name.
    private static Dictionary<string, string> OwnValues() =>
        OwnColour().Matches(Tokens).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToUpperInvariant());

    private static string Hex(MudColor color) => color.ToString(MudColorOutputFormats.Hex).ToUpperInvariant();

    private static string Stylesheet(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Theme", name));

    [GeneratedRegex(@"var\((--mud-[a-z0-9-]+)\s*[,)]")]
    private static partial Regex MudVariable();

    // A token whose value is its own: anything but a var() (a colour, a size).
    [GeneratedRegex(@"^\s*(--[a-z0-9-]+):\s*(?!var\()", RegexOptions.Multiline)]
    private static partial Regex OwnValue();

    [GeneratedRegex(@"^\s*(--[a-z0-9-]+):\s*(#[0-9A-Fa-f]{6});", RegexOptions.Multiline)]
    private static partial Regex OwnColour();

    [GeneratedRegex(@"var\((--(?!mud-)[a-z0-9-]+)\s*([,)])")]
    private static partial Regex TokenRead();
}
