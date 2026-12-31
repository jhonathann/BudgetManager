using System.Diagnostics.CodeAnalysis;
using Teddy.Ui.Shell;

namespace Teddy.Mobile;

[ExcludeFromCodeCoverage(Justification = "The app's entry point: it registers the shared screens' services, which Teddy.Ui.Tests cover, and the Android stores, tried on the phone (docs/development.md).")]
public static class MauiProgram
{
    /// <summary>The site's host: the API's, and the pairing links' (PairingLinkActivity).</summary>
    public const string Site = "budget.jhonathann.com";

    /// <summary>The API, as the web app reaches it: always over HTTPS (the device token travels in the request's body).</summary>
    private static readonly Uri ApiAddress = new($"https://{Site}/");

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddBudgetUi(ApiAddress);
        builder.Services.AddAppSession<Auth.KeystoreTokenStore>();
        builder.Services.AddAppOutbox<Outbox.FileOutboxStore>();
        builder.Services.AddAppMemory<Storage.PreferencesMemory>();
        builder.Services.AddAppCapture<Capture.AndroidCaptureDevice, Capture.FileCaptureStore>(); // D7: only on the phone
        builder.Services.AddAppTheme<Shell.AndroidTheme>(); // #212: the splash screen and the bars, in the look chosen
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
#else
        // Updates in Release only: «Teddy dev» (a debug build) has none, a release would replace Teddy, not it. The one
        // place that decides it: App mounts the update bar only when an installer is registered.
        builder.Services.AddAppUpdates<Updates.AndroidInstaller>();
#endif
        return builder.Build();
    }
}
