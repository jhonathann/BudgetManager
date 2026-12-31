using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Teddy.Ui.Shell;

namespace Teddy.Mobile.Shell;

/// <summary>
/// The look chosen, for the parts Android draws (#212): its own night mode for this app, which it keeps, so the next
/// splash screen has it before any of the app's code runs. It reaches the open window as the phone's setting does (its
/// colours in values and values-night, MainActivity's bars, App's page), and the web view's page too.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "One call to Android: tried on the phone (docs/development.md); when it is made is ShownTheme's, tested in Teddy.Ui.Tests, and what each look is to Android is source-checked in ShellTests.")]
internal sealed class AndroidTheme : IDeviceTheme
{
    public void Show(ThemeChoice choice) =>
        ((UiModeManager)Android.App.Application.Context.GetSystemService(Context.UiModeService)!).SetApplicationNightMode((int)(choice switch
        {
            ThemeChoice.Light => UiNightMode.No,
            ThemeChoice.Dark => UiNightMode.Yes,
            _ => UiNightMode.Auto, // for one app, Android's name for none of its own: as the phone is set
        }));
}
