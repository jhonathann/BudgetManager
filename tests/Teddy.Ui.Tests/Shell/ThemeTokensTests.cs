using System.Globalization;
using System.Text.RegularExpressions;
using MudBlazor;
using MudBlazor.Utilities;
using Teddy.Domain.Categories;
using Teddy.Domain.Members;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>
/// budget.css and the theme write each colour once between them (D28, #91). Its tokens read MudBlazor's variables,
/// which the theme provider writes, except two kinds: the design's own colours, which the theme doesn't have, and the
/// seven the pages show before the app starts (host.css: the loading screen, the bars), which repeat the theme's.
/// </summary>
public sealed partial class ThemeTokensTests : UiTestContext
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

    private static readonly string Tokens = Stylesheet("budget.css");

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
        Assert.True(OwnValues().TryGetValue(token, out var value), $"{token} has its own value in budget.css");
        var slot = typeof(Palette).GetProperty(property)!;
        Assert.Equal(value, (Hex((MudColor)slot.GetValue(Theme.PaletteLight)!), Hex((MudColor)slot.GetValue(Theme.PaletteDark)!)));
    }

    [Fact]
    public void The_page_s_bar_in_the_browser_takes_each_theme_s_page_colour()
    {
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Web", "index.html"));

        Assert.Contains($"<meta name=\"theme-color\" content=\"{Hex(Theme.PaletteLight.Background)}\" media=\"(prefers-color-scheme: light)\" />", page, StringComparison.Ordinal);
        Assert.Contains($"<meta name=\"theme-color\" content=\"{Hex(Theme.PaletteDark.Background)}\" media=\"(prefers-color-scheme: dark)\" />", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MudBlazor_s_colours_follow_the_device_when_the_app_starts_and_when_it_changes(bool dark)
    {
        JSInterop.Setup<bool>("mudThemeProvider.isDarkMode").SetResult(dark);

        var app = Render<Routes>();

        var provider = app.FindComponent<MudThemeProvider>();
        app.WaitForAssertion(() => Assert.Contains($"--mud-palette-background: {Shown(dark)}", provider.Markup, StringComparison.Ordinal));
        await app.InvokeAsync(() => provider.Instance.SystemDarkModeChangedAsync(!dark)); // as the device's setting changing does
        app.WaitForAssertion(() => Assert.Contains($"--mud-palette-background: {Shown(!dark)}", provider.Markup, StringComparison.Ordinal));

        string Shown(bool inDark)
        {
            var theme = provider.Instance.Theme!;
            return (inDark ? (Palette)theme.PaletteDark : theme.PaletteLight).Background.ToString();
        }
    }

    // What is read on what, in both themes: text at 4.5:1, a field's outline at 3:1 (WCAG AA).
    [Theory]
    [InlineData(nameof(Palette.TextPrimary), 4.5)]
    [InlineData(nameof(Palette.TextSecondary), 4.5)]
    [InlineData(nameof(Palette.TextDisabled), 4.5)] // --text-faint: «Sin gastos», a faint caption
    [InlineData(nameof(Palette.ActionDefault), 4.5)]
    [InlineData(nameof(Palette.DrawerText), 4.5)]
    [InlineData(nameof(Palette.Success), 4.5)]
    [InlineData(nameof(Palette.Warning), 4.5)]
    [InlineData(nameof(Palette.Error), 4.5)]
    [InlineData(nameof(Palette.LinesInputs), 3)]
    public void A_colour_reads_on_the_page_and_on_a_card_in_both_themes(string slot, double least)
    {
        foreach (var palette in new Palette[] { Theme.PaletteLight, Theme.PaletteDark })
        {
            var color = Hex((MudColor)typeof(Palette).GetProperty(slot)!.GetValue(palette)!);
            Assert.All([palette.Background, palette.Surface], on => Assert.True(
                Contrast(color, Hex(on)) >= least, $"{palette.GetType().Name}: {color} on {Hex(on)} is {Contrast(color, Hex(on)):0.00}:1"));
        }
    }

    [Theory]
    [InlineData("--primary-text")]
    [InlineData("--primary-text-strong")]
    [InlineData("--success-text")]
    [InlineData("--danger-text")]
    [InlineData("--danger-text-soft")]
    [InlineData("--text-placeholder")]
    public void The_design_s_own_text_colours_read_on_a_card_in_both_themes(string token)
    {
        var (light, dark) = OwnValues()[token];

        Assert.True(Contrast(light, Hex(Theme.PaletteLight.Surface)) >= 4.5, $"light: {light}");
        Assert.True(Contrast(dark, Hex(Theme.PaletteDark.Surface)) >= 4.5, $"dark: {dark}");
    }

    // A tile's letter on a tint of its own colour (.row-tile, 14 % at most), the hardest place for a swatch.
    [Fact]
    public void Every_category_s_and_person_s_colour_reads_as_a_letter_on_its_own_tint_in_the_light_theme()
    {
        var colors = CategoryColors.Palette.Concat(MemberColors.Palette).Append(MemberColors.Household).Distinct().ToList();

        Assert.All(colors, color =>
        {
            var shown = LightDark().Match(Swatches.Style(color));
            Assert.Equal(color, shown.Groups[2].Value); // the dark theme's: the colour itself
            var swatch = shown.Groups[1].Value;
            Assert.True(Contrast(swatch, Mix(swatch, Hex(Theme.PaletteLight.Surface), 0.14)) >= 4.5, $"{color}, shown {swatch}");
        });
        Assert.Equal(colors.Count, colors.Select(c => LightDark().Match(Swatches.Style(c)).Groups[1].Value).Distinct().Count()); // still told apart
    }

    [Fact]
    public void No_other_token_repeats_a_theme_colour()
    {
        var themes = typeof(Palette).GetProperties().Where(p => p.PropertyType == typeof(MudColor))
            .GroupBy(p => (Hex((MudColor)p.GetValue(Theme.PaletteLight)!), Hex((MudColor)p.GetValue(Theme.PaletteDark)!)))
            .ToDictionary(g => g.Key, g => g.First().Name);
        var allowed = BeforeStart.Select(row => row.Data.Item1).ToHashSet();

        var repeats = OwnValues().Where(t => !allowed.Contains(t.Key) && themes.ContainsKey(t.Value))
            .Select(t => $"{t.Key} = {themes[t.Value]}");

        Assert.Empty(repeats); // read it from MudBlazor's variable instead
    }

    [Fact]
    public void The_pages_own_styles_read_only_tokens_that_exist_before_the_app_starts()
    {
        // The loading screen and the error bar show before MudBlazor writes its variables: a token that reads one of
        // them is empty then, unless the rule gives a fallback.
        var own = OwnValue().Matches(Tokens).Select(m => m.Groups[1].Value).ToHashSet();
        var read = TokenRead().Matches(HostStyles).Where(m => m.Groups[2].Value == ")").Select(m => m.Groups[1].Value).Distinct();

        Assert.All(read, token => Assert.Contains(token, own));
    }

    private MudTheme? _theme;

    private MudTheme Theme => _theme ??= Render<Routes>().FindComponent<MudThemeProvider>().Instance.Theme!;

    // The tokens with a colour of their own, by name: in light and in dark (one #RRGGBB is both).
    private static Dictionary<string, (string Light, string Dark)> OwnValues() =>
        OwnColour().Matches(Tokens).ToDictionary(m => m.Groups[1].Value, m => m.Groups[4].Success
            ? (m.Groups[4].Value.ToUpperInvariant(), m.Groups[4].Value.ToUpperInvariant())
            : (m.Groups[2].Value.ToUpperInvariant(), m.Groups[3].Value.ToUpperInvariant()));

    // WCAG's contrast between two colours, from 1 to 21.
    private static double Contrast(string one, string other)
    {
        var (a, b) = (Luminance(one), Luminance(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string color)
    {
        var parts = Channels(color).Select(c => c / 255.0).Select(c => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)).ToArray();
        return (0.2126 * parts[0]) + (0.7152 * parts[1]) + (0.0722 * parts[2]);
    }

    private static string Mix(string color, string on, double share) =>
        "#" + string.Concat(Channels(color).Zip(Channels(on), (c, o) => ((int)Math.Round((c * share) + (o * (1 - share)))).ToString("X2", CultureInfo.InvariantCulture)));

    private static byte[] Channels(string color) => [.. Convert.FromHexString(color[1..])];

    private static string Hex(MudColor color) => color.ToString(MudColorOutputFormats.Hex).ToUpperInvariant();

    private static string Stylesheet(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Theme", name));

    [GeneratedRegex(@"var\((--mud-[a-z0-9-]+)\s*[,)]")]
    private static partial Regex MudVariable();

    // A token whose value is its own: anything but a var() (a colour, a size).
    [GeneratedRegex(@"^\s*(--[a-z0-9-]+):\s*(?!var\()", RegexOptions.Multiline)]
    private static partial Regex OwnValue();

    [GeneratedRegex(@"^\s*(--[a-z0-9-]+):\s*(?:light-dark\((#[0-9A-Fa-f]{6}), (#[0-9A-Fa-f]{6})\)|(#[0-9A-Fa-f]{6}));", RegexOptions.Multiline)]
    private static partial Regex OwnColour();

    [GeneratedRegex(@"light-dark\((#[0-9A-F]{6}), (#[0-9A-F]{6})\)")]
    private static partial Regex LightDark();

    [GeneratedRegex(@"var\((--(?!mud-)[a-z0-9-]+)\s*([,)])")]
    private static partial Regex TokenRead();
}
