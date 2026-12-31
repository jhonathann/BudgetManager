using MudBlazor;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>MudBlazor's colours are light or dark as the device is set (#212); budget.css's own follow it by themselves (ThemeTests, in a browser).</summary>
public sealed class ThemeFollowsDeviceTests : UiTestContext
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MudBlazor_s_colours_follow_the_device_when_the_app_starts_and_when_it_changes(bool dark)
    {
        JSInterop.Setup<bool>("mudThemeProvider.isDarkMode").SetResult(dark);

        var app = Render<Routes>();

        var provider = app.FindComponent<MudThemeProvider>();
        app.WaitForAssertion(() => Assert.Contains($"--mud-palette-background: {Page(dark)}", provider.Markup, StringComparison.Ordinal));
        await app.InvokeAsync(() => provider.Instance.SystemDarkModeChangedAsync(!dark)); // as the device's setting changing does
        app.WaitForAssertion(() => Assert.Contains($"--mud-palette-background: {Page(!dark)}", provider.Markup, StringComparison.Ordinal));

        string Page(bool inDark)
        {
            var theme = provider.Instance.Theme!;
            return (inDark ? (Palette)theme.PaletteDark : theme.PaletteLight).Background.ToString();
        }
    }
}
