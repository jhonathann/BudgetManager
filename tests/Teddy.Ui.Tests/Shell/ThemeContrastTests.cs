using System.Globalization;
using System.Text.RegularExpressions;
using MudBlazor;
using Teddy.Domain.Categories;
using Teddy.Domain.Members;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>What is read on what, in the light theme and the dark one (D28, #212): text at 4.5:1, what isn't text at 3:1 (WCAG AA).</summary>
public sealed partial class ThemeContrastTests : ThemeTestContext
{
    [Theory]
    [InlineData("--text", 4.5)]
    [InlineData("--text-2", 4.5)]
    [InlineData("--text-3", 4.5)]
    [InlineData("--text-muted", 4.5)]
    [InlineData("--text-faint", 4.5)]
    [InlineData("--text-placeholder", 4.5)]
    [InlineData("--primary-text", 4.5)]
    [InlineData("--primary-text-strong", 4.5)]
    [InlineData("--success", 4.5)]
    [InlineData("--success-text", 4.5)]
    [InlineData("--warning", 4.5)]
    [InlineData("--danger", 4.5)]
    [InlineData("--danger-text", 4.5)]
    [InlineData("--danger-text-soft", 4.5)]
    [InlineData("--border-input", 3)]
    [InlineData("--primary-focus", 3)]
    public void A_colour_reads_on_the_page_and_on_a_card_in_both_themes(string token, double least) =>
        Assert.All([false, true], dark => Assert.All(["--bg-page", "--bg-surface"], on => Reads(Shown(token, dark), Shown(on, dark), least)));

    [Theory]
    [InlineData("--success")]
    [InlineData("--warning")]
    [InlineData("--danger")]
    public void A_status_tag_reads_on_its_own_tint_on_a_selected_card_too(string status) =>
        Assert.All([false, true], dark => Assert.All(["--bg-surface", "--bg-raised"], on =>
            Reads(Shown(status, dark), Mix(Shown(status, dark), Shown(on, dark), 0.13), 4.5))); // .status-tag's tint

    [Fact]
    public void Text_reads_on_every_filled_message_in_both_themes() =>
        Assert.All(new Palette[] { Theme.PaletteLight, Theme.PaletteDark }, palette =>
        {
            Reads(Hex(palette.PrimaryContrastText), Hex(palette.Primary), 4.5);
            Reads(Hex(palette.SecondaryContrastText), Hex(palette.Secondary), 4.5);
            Reads(Hex(palette.InfoContrastText), Hex(palette.Info), 4.5);
            Reads(Hex(palette.SuccessContrastText), Hex(palette.Success), 4.5);
            Reads(Hex(palette.WarningContrastText), Hex(palette.Warning), 4.5);
            Reads(Hex(palette.ErrorContrastText), Hex(palette.Error), 4.5);
        });

    [Fact]
    public void A_tile_shows_on_a_card_in_both_themes() =>
        Assert.All([false, true], dark => Assert.NotEqual(Shown("--bg-surface", dark), Shown("--bg-tile", dark)));

    // A tile's letter on a tint of its own colour (.row-tile), the hardest place for a swatch.
    [Fact]
    public void Every_category_s_and_person_s_colour_reads_as_a_letter_on_its_own_tint_in_the_light_theme()
    {
        var tint = SwatchTint().Matches(Tokens).Max(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) / 100.0;
        var colors = CategoryColors.Palette.Concat(MemberColors.Palette).Append(MemberColors.Household).Distinct().ToList();

        Assert.All(colors, color =>
        {
            Assert.Equal(color, Half(Swatches.Style(color), dark: true)); // the dark theme's: the colour itself
            var light = Half(Swatches.Style(color), dark: false);
            Reads(light, Mix(light, Shown("--bg-surface", dark: false), tint), 4.5);
        });
        Assert.Equal(colors.Count, colors.Select(c => Half(Swatches.Style(c), dark: false)).Distinct().Count()); // still told apart
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_series_colours_are_told_apart(bool dark)
    {
        var series = Enumerable.Range(1, 7).Select(i => (Number: i, Lab: Lab(Shown($"--series-{i}", dark)))).ToList();

        // The distance between two colours as they are seen (CIE76): the design's closest two, in dark, are 15.6 apart.
        Assert.All(series.SelectMany(a => series.Where(b => b.Number > a.Number).Select(b => (a, b))), pair =>
        {
            var apart = Math.Sqrt(pair.a.Lab.Zip(pair.b.Lab, (x, y) => (x - y) * (x - y)).Sum());
            Assert.True(apart >= 15, $"{pair.a.Number} and {pair.b.Number}: {apart:0.0}");
        });
    }

    private static void Reads(string color, string on, double least) =>
        Assert.True(Contrast(color, on) >= least, $"{color} on {on} is {Contrast(color, on):0.00}:1");

    // WCAG's contrast between two colours, from 1 to 21.
    private static double Contrast(string one, string other)
    {
        var (a, b) = (Luminance(one), Luminance(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string color) => Light(color) is [var r, var g, var b] ? (0.2126 * r) + (0.7152 * g) + (0.0722 * b) : 0;

    private static double[] Lab(string color)
    {
        var (r, g, b) = Light(color) is [var red, var green, var blue] ? (red, green, blue) : default;
        var (x, y, z) = (Curve(((0.4124 * r) + (0.3576 * g) + (0.1805 * b)) / 0.95047), Curve(Luminance(color)), Curve(((0.0193 * r) + (0.1192 * g) + (0.9505 * b)) / 1.08883));
        return [(116 * y) - 16, 500 * (x - y), 200 * (y - z)];

        static double Curve(double t) => t > 0.008856 ? Math.Cbrt(t) : (7.787 * t) + (16.0 / 116);
    }

    // A colour's red, green and blue as light, from 0 to 1 (sRGB's curve undone).
    private static double[] Light(string color) =>
        [.. Channels(color).Select(c => c / 255.0).Select(c => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4))];

    private static string Mix(string color, string on, double share) =>
        "#" + string.Concat(Channels(color).Zip(Channels(on), (c, o) => ((int)Math.Round((c * share) + (o * (1 - share)))).ToString("X2", CultureInfo.InvariantCulture)));

    private static byte[] Channels(string color) => Convert.FromHexString(color[1..]);

    [GeneratedRegex(@"var\(--swatch, var\(--text-muted\)\) (\d+)%")]
    private static partial Regex SwatchTint();
}
