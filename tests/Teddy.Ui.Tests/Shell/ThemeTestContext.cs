using System.Text.RegularExpressions;
using MudBlazor;
using MudBlazor.Utilities;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>What the theme's tests share: the theme the app gives MudBlazor, and budget.css's tokens as each theme shows them.</summary>
public abstract partial class ThemeTestContext : UiTestContext
{
    protected static readonly string Tokens = Stylesheet("budget.css");

    /// <summary>The tokens of budget.css's <c>:root</c>, by name, with their values as written.</summary>
    protected static readonly IReadOnlyDictionary<string, string> Written =
        TokenWritten().Matches(Root().Match(Tokens).Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private MudTheme? _theme;

    protected MudTheme Theme => _theme ??= Render<Routes>().FindComponent<MudThemeProvider>().Instance.Theme!;

    protected Palette PaletteOf(bool dark) => dark ? Theme.PaletteDark : Theme.PaletteLight;

    /// <summary>The colour a token shows in a theme, following the tokens and MudBlazor's variables it reads.</summary>
    protected string Shown(string token, bool dark)
    {
        var value = Half(Written[token], dark);
        if (!value.StartsWith("var(", StringComparison.Ordinal))
        {
            return value.ToUpperInvariant();
        }

        var read = value[4..^1];
        return read.StartsWith(MudPalette, StringComparison.Ordinal)
            ? Hex((MudColor)typeof(Palette).GetProperty(read[MudPalette.Length..].Replace("-", "", StringComparison.Ordinal),
                System.Reflection.BindingFlags.IgnoreCase | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)!.GetValue(PaletteOf(dark))!)
            : Shown(read, dark);
    }

    /// <summary>The part of a value a theme takes: light-dark()'s first or second, or all of it.</summary>
    protected static string Half(string value, bool dark) =>
        LightDark().Match(value) is { Success: true } pair ? pair.Groups[dark ? 2 : 1].Value : value;

    protected static string Hex(MudColor color) => color.ToString(MudColorOutputFormats.Hex).ToUpperInvariant();

    protected static string Stylesheet(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Theme", name));

    private const string MudPalette = "--mud-palette-";

    [GeneratedRegex(@"^:root \{.*?^\}", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Root();

    [GeneratedRegex(@"^\s*(--[a-z0-9-]+):\s*([^;]+);", RegexOptions.Multiline)]
    private static partial Regex TokenWritten();

    // A pair of colours, each a value or another token's.
    [GeneratedRegex(@"light-dark\((#[0-9A-Fa-f]{6}|var\([a-z0-9-]+\)), (#[0-9A-Fa-f]{6}|var\([a-z0-9-]+\))\)")]
    private static partial Regex LightDark();
}
