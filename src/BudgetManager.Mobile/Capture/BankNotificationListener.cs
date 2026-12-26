using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Service.Notification;
using AndroidX.Core.App;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Mobile.Capture;

/// <summary>
/// Hears the phone's notifications once the user gave Teddy access (D7, #111), and hands each one, as Android reports
/// it, to <see cref="CapturedNotifications"/>, which decides what is noted and kept (ongoing ones and group summaries
/// aren't). Teddy's own are left out here. Android starts it, in Teddy's own process, and only the system may bind to
/// it (the permission).
/// </summary>
// Its name fixed: the access the user gave names it, and a new name would need it given again. No label of its own:
// Android's list of apps with notification access shows the app's («Teddy dev» for a debug build).
[Service(Name = "com.jhonathann.budget.BankNotificationListener", Exported = true,
    Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE")]
[IntentFilter(["android.service.notification.NotificationListenerService"])]
[ExcludeFromCodeCoverage(Justification = "Android's notification plumbing: tried on the phone (docs/development.md); what is noted and kept, and which notifications count, is CapturedNotifications', tested in BudgetManager.Ui.Tests.")]
public sealed class BankNotificationListener : NotificationListenerService
{
    private readonly Dictionary<string, string> _labels = [];

    // Whether Android has the listener connected now (it calls OnListenerConnected and OnListenerDisconnected).
    private static volatile bool _connected;

    /// <summary>
    /// Has Android connect the listener again when Teddy starts with access given and it is still disconnected a moment
    /// later: a stopped app (force-stopped, or killed by the phone, as Xiaomi does from Recents) stays disconnected, and
    /// would miss every notification. Asking for a rebind isn't enough there; turning the listener off and on, for
    /// Android a change of the app, is.
    /// </summary>
    public static void Reconnect(Context context)
    {
        if (NotificationManagerCompat.GetEnabledListenerPackages(context)?.Contains(context.PackageName!) != true)
        {
            return;
        }

        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
        {
            if (_connected)
            {
                return;
            }

            try
            {
                var listener = new ComponentName(context, Java.Lang.Class.FromType(typeof(BankNotificationListener)));
                context.PackageManager!.SetComponentEnabledSetting(listener, ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
                context.PackageManager.SetComponentEnabledSetting(listener, ComponentEnabledState.Default, ComponentEnableOption.DontKillApp);
            }
            catch (Java.Lang.Exception)
            {
                // Not reconnected: the next start tries again (or the user turns access off and on).
            }
        }, TaskScheduler.Default);
    }

    public override void OnListenerConnected()
    {
        base.OnListenerConnected();
        _connected = true;
    }

    public override void OnListenerDisconnected()
    {
        _connected = false;
        base.OnListenerDisconnected();
    }

    public override void OnNotificationPosted(StatusBarNotification? sbn)
    {
        if (sbn?.Notification is not { } notification || sbn.PackageName is not { } app || app == PackageName)
        {
            return;
        }

        var extras = notification.Extras;
        var posted = new PostedNotification(
            app, Label(notification, app), sbn.Key, DateTimeOffset.FromUnixTimeMilliseconds(sbn.PostTime),
            extras?.GetCharSequence(Notification.ExtraTitle)?.ToString(),
            (extras?.GetCharSequence(Notification.ExtraBigText) ?? extras?.GetCharSequence(Notification.ExtraText))?.ToString(),
            Ongoing: sbn.IsOngoing, Summary: notification.Flags.HasFlag(NotificationFlags.GroupSummary));
        if (IPlatformApplication.Current?.Services.GetService<CapturedNotifications>() is { } captured)
        {
            _ = KeepAsync(captured, posted);
        }
    }

    private static async Task KeepAsync(CapturedNotifications captured, PostedNotification posted)
    {
        try
        {
            await captured.SeenAsync(posted);
        }
        catch (IOException)
        {
            // Not kept (the phone's storage failed): the next notification tries again.
        }
    }

    // The app's name: from the notification itself (it carries its app's info, which needs no permission to read
    // other apps), else its package name; remembered, as an app's resources are loaded to read it.
    private string Label(Notification notification, string app)
    {
        if (_labels.TryGetValue(app, out var known))
        {
            return known;
        }

#pragma warning disable CA1422 // the typed GetParcelable is newer than what needs no reflection here; the result is the same
        var label = notification.Extras?.GetParcelable("android.appInfo") is ApplicationInfo info
            ? PackageManager?.GetApplicationLabel(info) ?? app
            : app;
#pragma warning restore CA1422
        _labels[app] = label;
        return label;
    }
}
