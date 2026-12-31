using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MudBlazor.Services;
using Teddy.Ui.Auth;
using Teddy.Ui.Capture;
using Teddy.Ui.Movements;
using Teddy.Ui.Outbox;
using Teddy.Ui.Updates;

namespace Teddy.Ui.Shell;

public static class UiServices
{
    /// <summary>
    /// What the shared screens need from any app that hosts them (the web app, the Android app), given the API's
    /// address. The session goes through the browser (auth.js, which always talks to its own origin: the web app is
    /// served by the API, D28) unless the app says otherwise (<see cref="AddAppSession{TStore}"/>), and so does the
    /// outbox (IndexedDB, unless <see cref="AddAppOutbox{TStore}"/>) and what the device remembers (localStorage, unless
    /// <see cref="AddAppMemory{TMemory}"/>).
    /// </summary>
    public static IServiceCollection AddBudgetUi(this IServiceCollection services, Uri apiBaseAddress)
    {
        services.AddMudServices();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<Formats>();
        services.AddScoped(_ => new HttpClient { BaseAddress = apiBaseAddress });
        services.AddSingleton(new SiteAddress(apiBaseAddress)); // the API serves the web app: one address for both
        services.TryAddScoped<ISessionTransport, BrowserTransport>();
        services.AddScoped<DeviceSession>();
        services.AddScoped<ApiClient>();
        services.AddScoped<AppFocus>();
        services.AddScoped<AppConnection>();
        services.AddScoped<SignOut>();
        services.AddScoped(sp => new ShownMonth(sp.GetRequiredService<Formats>().Today)); // one for the app (#91)
        services.AddScoped<ShownTheme>(); // likewise (#212)
        services.AddScoped<NewMovementShortcut>();
        services.AddSingleton<NewMovementLaunch>(); // asked from outside the screens (#126), before they exist too
        services.AddSingleton<PairingLaunch>(); // likewise (#122): a pairing link opened in the app
        services.AddScoped<BusyScreen>(); // what such a request must not take the screen away from
        services.TryAddSingleton<IOutboxStore, IndexedDbOutboxStore>(); // the browser's, unless the app says otherwise (D6)
        services.TryAddSingleton<IDeviceMemory, BrowserMemory>(); // likewise
        services.TryAddSingleton<IDeviceTheme, NoDeviceTheme>(); // the page alone, unless the app has parts of its own (#212)
        services.TryAddSingleton<ICaptureDevice, NoCaptureDevice>(); // nothing to capture, unless the app captures (D7)
        services.TryAddSingleton<ICaptureStore, NoCaptureStore>(); // likewise: nothing kept
        services.TryAddSingleton<CapturedNotifications>(); // signing out forgets what the phone kept (AuthGate)
        services.AddSingleton<MovementOutbox>(); // the device's queue, whatever the containers
        services.AddScoped<OutboxSender>();
        return services;
    }

    /// <summary>
    /// For an app that hosts the screens (#108: the Android app): the session goes through <see cref="AppTransport"/>,
    /// with the device token in <typeparamref name="TStore"/>, instead of the browser's cookie. Before or after
    /// <see cref="AddBudgetUi"/>.
    /// </summary>
    public static IServiceCollection AddAppSession<TStore>(this IServiceCollection services)
        where TStore : class, IDeviceTokenStore
    {
        services.TryAddSingleton<IDeviceTokenStore, TStore>(); // the device's, like its turn: one, whatever the containers
        services.TryAddSingleton<DeviceTurn>(); // one turn at the server for the device
        services.Replace(ServiceDescriptor.Scoped<ISessionTransport, AppTransport>());
        return services;
    }

    /// <summary>
    /// For an app that keeps its outbox in its own place (D6, #110: the Android app, a file), not the browser's
    /// IndexedDB: new movements that got no answer are kept in <typeparamref name="TStore"/>, one for the device, and
    /// sent later. Before or after <see cref="AddBudgetUi"/>.
    /// </summary>
    public static IServiceCollection AddAppOutbox<TStore>(this IServiceCollection services)
        where TStore : class, IOutboxStore
    {
        services.Replace(ServiceDescriptor.Singleton<IOutboxStore, TStore>());
        return services;
    }

    /// <summary>
    /// For an app that captures notifications (D7, #111: the Android app): <typeparamref name="TDevice"/> gives access
    /// to them, and <typeparamref name="TStore"/> keeps what is captured, only on the phone. Before or after
    /// <see cref="AddBudgetUi"/>.
    /// </summary>
    public static IServiceCollection AddAppCapture<TDevice, TStore>(this IServiceCollection services)
        where TDevice : class, ICaptureDevice
        where TStore : class, ICaptureStore
    {
        services.Replace(ServiceDescriptor.Singleton<ICaptureDevice, TDevice>());
        services.Replace(ServiceDescriptor.Singleton<ICaptureStore, TStore>());
        return services;
    }

    /// <summary>
    /// For an app that keeps what the device remembers in its own place (D6, #110: the Android app, its preferences),
    /// not the browser's localStorage. Before or after <see cref="AddBudgetUi"/>.
    /// </summary>
    public static IServiceCollection AddAppMemory<TMemory>(this IServiceCollection services)
        where TMemory : class, IDeviceMemory
    {
        services.Replace(ServiceDescriptor.Singleton<IDeviceMemory, TMemory>());
        return services;
    }

    /// <summary>
    /// For an app with parts the device draws (#212: the Android app, its splash screen and system bars):
    /// <typeparamref name="TTheme"/> shows them in the look chosen. Before or after <see cref="AddBudgetUi"/>.
    /// </summary>
    public static IServiceCollection AddAppTheme<TTheme>(this IServiceCollection services)
        where TTheme : class, IDeviceTheme
    {
        services.Replace(ServiceDescriptor.Singleton<IDeviceTheme, TTheme>());
        return services;
    }

    /// <summary>
    /// For an app that installs its own updates (D13, D33: the Android app), which mounts <see cref="UpdateBar"/>: it
    /// offers a newer release from GitHub, and <typeparamref name="TInstaller"/> hands it to the phone's installer.
    /// </summary>
    public static IServiceCollection AddAppUpdates<TInstaller>(this IServiceCollection services)
        where TInstaller : class, IAppInstaller
    {
        services.TryAddSingleton<IAppInstaller, TInstaller>();
        services.TryAddSingleton(sp => new Releases(sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}
