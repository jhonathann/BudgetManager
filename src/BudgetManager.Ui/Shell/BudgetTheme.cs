using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The app's look: MudBlazor's Material theme in the family's colors. Text uses the device's own fonts, so
/// nothing is downloaded from another site (the browser security policy allows this origin only).
/// </summary>
internal static class BudgetTheme
{
    internal static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#2E7D32",
            AppbarBackground = "#2E7D32",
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
