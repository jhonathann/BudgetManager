namespace Teddy.Ui.Shell;

/// <summary>
/// How a category's or a person's colour is drawn (#212). The palettes were chosen for the dark surfaces, so the light
/// theme shows a darker version of each, 4.5:1 or more as a letter on its own tint; what is stored doesn't change.
/// </summary>
public static class Swatches
{
    private static readonly Dictionary<string, string> OnLight = new(StringComparer.Ordinal)
    {
        ["#5BD46A"] = "#1E772C",
        ["#8FA3B8"] = "#546C85",
        ["#A6EBAE"] = "#4A7210",
        ["#7FB2FF"] = "#1D5FD1",
        ["#F49AC1"] = "#B8346F",
        ["#5FD4D0"] = "#0F7285",
        ["#B69CFF"] = "#6D3FE0",
        ["#F5C451"] = "#8A6200",
        ["#FF9F6B"] = "#AE4811",
        ["#E8E27A"] = "#706B10",
        ["#6FD6A8"] = "#0E7560",
        ["#9CC3FF"] = "#396BA4",
        ["#E6A6FF"] = "#9A2FC4",
        ["#FF7FA8"] = "#C2185B",
        ["#819683"] = "#5C6E5E", // «Hogar» (MemberColors.Household)
    };

    /// <summary>
    /// The style giving <paramref name="color"/>, one of the palettes', to what shows it (budget.css's <c>--swatch</c>):
    /// its light theme's version, then the colour itself, which the browser picks from.
    /// </summary>
    public static string Style(string color) => $"--swatch: light-dark({OnLight[color]}, {color})";
}
