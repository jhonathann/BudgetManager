using System.Diagnostics.CodeAnalysis;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Mobile;

[ExcludeFromCodeCoverage(Justification = "The app's entry point: it registers the shared screens' services, which BudgetManager.Ui.Tests cover, and the Android stores, tried on the phone (docs/development.md).")]
public static class MauiProgram
{
    /// <summary>The API, as the web app reaches it: always over HTTPS (the device token travels in the request's body).</summary>
    private static readonly Uri ApiAddress = new("https://budget.jhonathann.com/");

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddBudgetUi(ApiAddress);
        builder.Services.AddAppSession<Auth.KeystoreTokenStore>();
        builder.Services.AddAppOutbox<Outbox.FileOutboxStore>();
        builder.Services.AddAppMemory<Storage.PreferencesMemory>();
        builder.Services.AddAppUpdates<Updates.AndroidInstaller>();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
#endif
        return builder.Build();
    }
}
