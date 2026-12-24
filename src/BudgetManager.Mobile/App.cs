using System.Diagnostics.CodeAnalysis;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components.WebView.Maui;

namespace BudgetManager.Mobile;

/// <summary>The app's one window: the shared screens (Routes) in a WebView, on the dark page colour while they load.</summary>
[ExcludeFromCodeCoverage(Justification = "Only mounts the shared Routes component, which BudgetManager.Ui.Tests cover; tried on the phone.")]
public sealed class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var screens = new BlazorWebView { HostPage = "wwwroot/index.html" };
        screens.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Routes) });
        var page = new ContentPage { Content = screens, BackgroundColor = Color.FromArgb("#07120A") };
        return new Window(page) { Title = AppName.Value };
    }
}
