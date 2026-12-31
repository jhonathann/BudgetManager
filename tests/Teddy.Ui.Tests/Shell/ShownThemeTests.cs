using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>
/// MudBlazor's colours are light or dark as the device is set, or as chosen on it (#212). budget.css's own follow by
/// themselves, with theme.js (ThemeTests and ThemeChoiceTests, in a browser).
/// </summary>
public sealed class ShownThemeTests : UiTestContext
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task By_default_the_app_follows_the_device_when_it_starts_and_when_it_changes(bool dark)
    {
        DeviceIs(dark);

        var app = Render<Routes>();

        Shows(app, dark);
        await DeviceTurnsAsync(app, !dark);
        Shows(app, !dark);
    }

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public void A_theme_chosen_before_shows_from_the_start_and_the_device_isnt_followed(string kept, bool dark)
    {
        JSInterop.Setup<string?>("teddyTheme.chosen").SetResult(kept);
        DeviceIs(!dark);

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal(dark ? ThemeChoice.Dark : ThemeChoice.Light, Theme.Choice));
        Shows(app, dark);
        Assert.False(Follows(app));
    }

    [Theory]
    [InlineData(ThemeChoice.Light, "light", false)]
    [InlineData(ThemeChoice.Dark, "dark", true)]
    public async Task Choosing_one_keeps_it_and_shows_it_and_automatic_goes_back_to_the_device_s(ThemeChoice choice, string name, bool dark)
    {
        DeviceIs(!dark);
        var app = Render<Routes>();
        Shows(app, !dark);

        await app.InvokeAsync(() => Theme.ChooseAsync(choice));
        Shows(app, dark);
        Assert.False(Follows(app));
        await app.InvokeAsync(() => Theme.ChooseAsync(ThemeChoice.Automatic));
        Shows(app, !dark);
        Assert.True(Follows(app));

        Assert.Equal([name, null], JSInterop.Invocations["teddyTheme.choose"].Select(i => (string?)i.Arguments[0]));
    }

    private ShownTheme Theme => Services.GetRequiredService<ShownTheme>();

    private void DeviceIs(bool dark) => JSInterop.Setup<bool>("mudThemeProvider.isDarkMode").SetResult(dark);

    private static bool Follows(IRenderedComponent<Routes> app) => app.FindComponent<MudThemeProvider>().Instance.GetState(p => p.ObserveSystemDarkModeChange);

    // As the device's setting changing does.
    private static Task DeviceTurnsAsync(IRenderedComponent<Routes> app, bool dark) =>
        app.InvokeAsync(() => app.FindComponent<MudThemeProvider>().Instance.SystemDarkModeChangedAsync(dark));

    private static void Shows(IRenderedComponent<Routes> app, bool dark)
    {
        var provider = app.FindComponent<MudThemeProvider>();
        var theme = provider.Instance.Theme!;
        var page = (dark ? (Palette)theme.PaletteDark : theme.PaletteLight).Background.ToString();
        app.WaitForAssertion(() => Assert.Contains($"--mud-palette-background: {page}", provider.Markup, StringComparison.Ordinal));
    }
}
