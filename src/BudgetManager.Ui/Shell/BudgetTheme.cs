using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The app's look: MudBlazor's Material theme in the family's colors. Text uses the device's own fonts, so
/// nothing is downloaded from another site (the browser security policy allows this origin only).
/// </summary>
internal static class BudgetTheme
{
    /// <summary>
    /// The app's color. The browser shows it before the app loads, so the web app's static files repeat it:
    /// index.html (theme-color), manifest.webmanifest (theme_color) and css/app.css (the loading ring).
    /// </summary>
    internal const string Green = "#2E7D32";

    internal static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = Green,
            AppbarBackground = Green,
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["system-ui", "-apple-system", "Segoe UI", "Roboto", "Helvetica Neue", "Arial", "sans-serif"],
            },
        },
    };
}
