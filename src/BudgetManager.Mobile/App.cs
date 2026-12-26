using System.Diagnostics.CodeAnalysis;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using BudgetManager.Ui.Updates;
using Microsoft.AspNetCore.Components.WebView.Maui;

namespace BudgetManager.Mobile;

/// <summary>
/// The app's one window: the shared screens (Routes) in a WebView, on the dark page colour while they load. The page
/// keeps clear of the status and navigation bars and of the keyboard (since Android 15 an app draws under them unless it
/// says otherwise), so the bars sit on the page colour. For the keyboard that takes the window resizing rather than
/// panning (#136): MAUI applies its own setting when the window starts, over the activity's, and keeps the page clear
/// of the keyboard only then. A window Android destroys takes its screens with it (#142).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Only mounts the shared Routes and UpdateBar (when the app has updates) components, which BudgetManager.Ui.Tests cover, and disconnects a destroyed window's web view (#142); source-checked in ShellTests, tried on the phone.")]
public sealed class App : Microsoft.Maui.Controls.Application
{
    public App() =>
        Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.Application.UseWindowSoftInputModeAdjust(
            this.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>(), Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.WindowSoftInputModeAdjust.Resize);

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var screens = new BlazorWebView { HostPage = "wwwroot/index.html" };
        // Opened by the widget or the icon's shortcut (#126), the screens start on Movimientos, this month in the address
        // already (as the screen would write it, so it still follows the date): until the address first changes, MudBlazor
        // takes any change for leaving the page and closes the dialogs, so the screen's own write closed the form (#142).
        var services = IPlatformApplication.Current!.Services;
        if (services.GetRequiredService<NewMovementLaunch>().Waiting)
        {
            var month = Months.Format(Months.Of(services.GetRequiredService<Formats>().Today()));
            screens.StartPath = $"/{ShellLinks.Movements.Href}?{ShownMonth.Parameter}={month}";
        }

        screens.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Routes) });
        // Outside the screens' sign-in, so a phone that can't sign in is still offered the version that fixes it (D33).
        // Only with updates (MauiProgram decides: «Teddy dev», a debug build, has none).
        if (IPlatformApplication.Current!.Services.GetService<IAppInstaller>() is not null)
        {
            screens.RootComponents.Add(new RootComponent { Selector = "#update-bar", ComponentType = typeof(UpdateBar) });
        }
        var page = new ContentPage
        {
            Content = screens,
            BackgroundColor = Color.FromArgb("#07120A"),
            SafeAreaEdges = SafeAreaEdges.All,
        };
        var window = new Window(page) { Title = AppName.Value };
        // Back closes the window while the app lives on, and MAUI doesn't dispose a closed window's screens by itself:
        // they would go on acting unseen (taking the widget's request, sending, reloading, #142). Disconnecting the web
        // view disposes them and their services, in the background (MAUI's default: it doesn't block the main thread).
        window.Destroying += (_, _) => screens.Handler?.DisconnectHandler();
        return window;
    }
}
