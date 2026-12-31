using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Service.Notification;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Mobile.Capture;

/// <summary>
/// Hears the phone's notifications once the user gave Teddy access (D7, #111), and hands each one, as Android reports
/// it, to <see cref="CapturedNotifications"/>, which decides what is noted and kept (ongoing ones and group summaries
/// aren't); when it connects, the apps of those already showing, never what they say (#151). Teddy's own are left out here. Android starts it, in Teddy's own process, and only the system may bind to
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
    private readonly ConcurrentDictionary<string, string> _labels = []; // read on the main thread and, on connecting, off it

    /// <summary>Whether Android has the listener connected now (AndroidCaptureDevice reconnects it when not).</summary>
    internal static bool Connected => _connected;

    private static volatile bool _connected;

    public override void OnListenerConnected()
    {
        base.OnListenerConnected();
        _connected = true;
        _ = Task.Run(NoteShowing); // not on the main thread: every app's name is loaded, often as Teddy is starting
    }

    public override void OnListenerDisconnected()
    {
        _connected = false;
        base.OnListenerDisconnected();
    }

    // The apps of the notifications already showing (#151): their titles and texts aren't read.
    private void NoteShowing()
    {
        try
        {
            var showing = new List<ShowingNotification>();
            foreach (var sbn in GetActiveNotifications() ?? [])
            {
                if (sbn?.Notification is { } notification && sbn.PackageName is { } app && app != PackageName)
                {
                    showing.Add(new ShowingNotification(
                        app, Label(notification, app), PostedAt(sbn), Ongoing: sbn.IsOngoing, Summary: IsSummary(notification)));
                }
            }

            // Not awaited: it never throws (a storage failure only leaves them out).
            _ = Captured?.ShowingAsync(showing);
        }
        catch (Java.Lang.Exception)
        {
            // Disconnected again meanwhile, or too many for Android to hand over: each app is noted when it next posts.
        }
    }

    public override void OnNotificationPosted(StatusBarNotification? sbn)
    {
        if (sbn?.Notification is not { } notification || sbn.PackageName is not { } app || app == PackageName)
        {
            return;
        }

        var extras = notification.Extras;
        var posted = new PostedNotification(
            app, Label(notification, app), sbn.Key, PostedAt(sbn),
            extras?.GetCharSequence(Notification.ExtraTitle)?.ToString(),
            (extras?.GetCharSequence(Notification.ExtraBigText) ?? extras?.GetCharSequence(Notification.ExtraText))?.ToString(),
            Ongoing: sbn.IsOngoing, Summary: IsSummary(notification));
        // Not awaited: it never throws (a storage failure only leaves this one out).
        _ = Captured?.SeenAsync(posted);
    }

    private static CapturedNotifications? Captured => IPlatformApplication.Current?.Services.GetService<CapturedNotifications>();

    private static DateTimeOffset PostedAt(StatusBarNotification sbn) => DateTimeOffset.FromUnixTimeMilliseconds(sbn.PostTime);

    private static bool IsSummary(Notification notification) => notification.Flags.HasFlag(NotificationFlags.GroupSummary);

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
