using System.Text.RegularExpressions;
using MudBlazor;
using MudBlazor.Utilities;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>
/// budget.css and the theme write each colour once between them (D28, #91). Its tokens read MudBlazor's variables,
/// which the theme provider writes, except two kinds: the design's own colours, which the theme doesn't have, and the
/// seven the pages show before the app starts (host.css: the loading screen, the bars), which repeat the theme's.
/// </summary>
public sealed partial class ThemeTokensTests : ThemeTestContext
{
    // The tokens host.css needs before the app starts, and the theme colour each repeats.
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

    // What both apps' pages style before the app starts: host.css (the loading screen, #127, and the bars).
    private static readonly string HostStyles = Stylesheet("host.css");

    [Fact]
    public void Every_MudBlazor_variable_the_stylesheets_read_is_written_by_the_theme_provider()
    {
        var written = string.Concat(Render<Routes>().FindAll("style").Select(e => e.TextContent));
        var read = MudVariable().Matches(Tokens + HostStyles).Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.NotEmpty(read);
        Assert.All(read, name => Assert.Contains($"{name}:", written, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(BeforeStart))]
    public void The_tokens_needed_before_the_app_starts_repeat_the_theme_s_colours(string token, string property)
    {
        Assert.DoesNotContain("var(", Written[token], StringComparison.Ordinal);
        Assert.All([false, true], dark => Assert.Equal(Hex((MudColor)typeof(Palette).GetProperty(property)!.GetValue(PaletteOf(dark))!), Shown(token, dark)));
    }

    [Fact]
    public void The_page_s_bar_in_the_browser_takes_each_theme_s_page_colour()
    {
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Web", "index.html"));

        Assert.Contains($"<meta name=\"theme-color\" content=\"{Hex(Theme.PaletteLight.Background)}\" media=\"(prefers-color-scheme: light)\" />", page, StringComparison.Ordinal);
        Assert.Contains($"<meta name=\"theme-color\" content=\"{Hex(Theme.PaletteDark.Background)}\" media=\"(prefers-color-scheme: dark)\" />", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("values", false)]
    [InlineData("values-night", true)]
    public void The_android_app_s_bars_and_splash_screen_take_each_theme_s_page_colour(string folder, bool dark)
    {
        Assert.Equal(Hex(PaletteOf(dark).Background), AndroidColors(folder)["teddy_page"]);
        Assert.All(["colorPrimary", "colorPrimaryDark", "maui_splash_color"], name => Assert.Equal("@color/teddy_page", AndroidColors("values")[name]));

        static Dictionary<string, string> AndroidColors(string folder) =>
            System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", folder, "colors.xml"))
                .Descendants("color").ToDictionary(c => c.Attribute("name")!.Value, c => c.Value);
    }

    [Fact]
    public void The_android_app_s_splash_image_has_no_colour_of_its_own()
    {
        // MAUI would paint it into the image: a square around the coin in the other theme.
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", "Teddy.Mobile.csproj"));

        Assert.Null(project.Descendants("MauiSplashScreen").Single().Attribute("Color"));
    }

    [Fact]
    public void The_android_app_s_window_takes_each_theme_s_page_colour()
    {
        var app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "App.cs.txt"));

        Assert.Contains($"page.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb(\"{Hex(Theme.PaletteLight.Background)}\"), Color.FromArgb(\"{Hex(Theme.PaletteDark.Background)}\"));", app, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_other_token_repeats_a_theme_colour(bool dark)
    {
        var theme = typeof(Palette).GetProperties().Where(p => p.PropertyType == typeof(MudColor))
            .GroupBy(p => Hex((MudColor)p.GetValue(PaletteOf(dark))!)).ToDictionary(g => g.Key, g => g.First().Name);
        var allowed = BeforeStart.Select(row => row.Data.Item1).ToHashSet();

        var repeats = Written.Where(t => !allowed.Contains(t.Key) && theme.ContainsKey(Half(t.Value, dark).ToUpperInvariant()))
            .Select(t => $"{t.Key} = {theme[Half(t.Value, dark).ToUpperInvariant()]}");

        Assert.Empty(repeats); // read it from MudBlazor's variable, or the token that does, instead
    }

    [Fact]
    public void The_pages_own_styles_read_only_tokens_that_exist_before_the_app_starts()
    {
        // The loading screen and the error bar show before MudBlazor writes its variables: a token that reads one of
        // them, itself or through another token, is empty then, unless the rule gives a fallback.
        var read = Unguarded(HostStyles).Distinct().ToList();

        Assert.NotEmpty(read);
        Assert.All(read, token => Assert.False(NeedsMudBlazor(token), token));

        static bool NeedsMudBlazor(string token) =>
            token.StartsWith("--mud-", StringComparison.Ordinal) || (Written.TryGetValue(token, out var value) && Unguarded(value).Any(NeedsMudBlazor));

        static IEnumerable<string> Unguarded(string css) =>
            VariableRead().Matches(css).Where(m => m.Groups[2].Value == ")").Select(m => m.Groups[1].Value);
    }

    [GeneratedRegex(@"var\((--mud-[a-z0-9-]+)\s*[,)]")]
    private static partial Regex MudVariable();

    [GeneratedRegex(@"var\((--[a-z0-9-]+)\s*([,)])")]
    private static partial Regex VariableRead();
}
