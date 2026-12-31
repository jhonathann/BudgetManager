using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_the_script_the_app_follows_the_device(bool dark)
    {
        JSInterop.Setup<string?>("teddyTheme.chosen").SetException(new JSException("teddyTheme is undefined")); // it didn't load
        DeviceIs(dark);

        var app = Render<Routes>();

        Shows(app, dark);
        Assert.True(Follows(app));
    }

    [Fact]
    public async Task The_choice_is_read_and_changed_with_no_screen_shown_too()
    {
        JSInterop.Setup<string?>("teddyTheme.chosen").SetResult("dark");

        await Theme.LoadAsync();

        Assert.Equal(ThemeChoice.Dark, Theme.Choice);
        await Theme.ChooseAsync(ThemeChoice.Light);
        Assert.Equal(ThemeChoice.Light, Theme.Choice);
    }

    [Fact]
    public void Without_the_script_a_look_picked_goes_back_to_the_one_shown()
    {
        JSInterop.SetupVoid("teddyTheme.choose", _ => true).SetException(new JSException("teddyTheme is undefined"));
        var picker = Render<ThemePicker>();

        picker.FindAll("input")[1].Click();

        picker.WaitForAssertion(() => Assert.Equal([true, false, false], picker.FindAll("input").Select(i => i.HasAttribute("checked"))));
        Assert.Equal(ThemeChoice.Automatic, Theme.Choice);
    }

    [Fact]
    public void The_picker_s_radios_are_named_and_explained_by_its_texts()
    {
        var picker = Render<ThemePicker>();

        var group = picker.Find("[role='radiogroup']");
        Assert.Equal("Apariencia en este dispositivo", picker.Find($"#{group.GetAttribute("aria-labelledby")}").TextContent);
        Assert.StartsWith("Con «Automático»", picker.Find($"#{group.GetAttribute("aria-describedby")}").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_picker_shows_a_choice_read_after_it()
    {
        JSInterop.Setup<string?>("teddyTheme.chosen").SetResult("light");
        var picker = Render<ThemePicker>();
        Assert.Equal([true, false, false], Picked());

        await picker.InvokeAsync(Theme.LoadAsync);

        picker.WaitForAssertion(() => Assert.Equal([false, true, false], Picked()));

        IEnumerable<bool> Picked() => picker.FindAll("input").Select(i => i.HasAttribute("checked"));
    }

    [Fact]
    public async Task The_device_s_own_parts_go_with_it_before_the_screens_ask_the_device()
    {
        var device = new FakeDeviceTheme();
        Services.AddSingleton<IDeviceTheme>(device);
        JSInterop.Setup<string?>("teddyTheme.chosen").SetResult("light");
        var toldFirst = new List<int>();
        Theme.Changed += () => toldFirst.Add(device.Shown.Count);

        await Theme.LoadAsync(); // the next start too: what the page keeps is what counts
        await Theme.ChooseAsync(ThemeChoice.Dark);
        await Theme.ChooseAsync(ThemeChoice.Automatic);

        Assert.Equal([ThemeChoice.Light, ThemeChoice.Dark, ThemeChoice.Automatic], device.Shown);
        Assert.Equal([1, 2, 3], toldFirst);
    }

    [Fact]
    public async Task Going_back_to_automatic_follows_the_device_before_it_says_how_it_is_set()
    {
        // Followed only once it answers, a change in between would be lost (in the Android app the choice itself makes one).
        JSInterop.Setup<string?>("teddyTheme.chosen").SetResult("light");
        DeviceIs(true);
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.False(Follows(app)));
        var answer = JSInterop.Setup<bool>("mudThemeProvider.isDarkMode");

        await app.InvokeAsync(() => Theme.ChooseAsync(ThemeChoice.Automatic));

        app.WaitForAssertion(() => Assert.True(Follows(app)));
        Shows(app, false); // not answered yet
        answer.SetResult(true);
        Shows(app, true);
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
