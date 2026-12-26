using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content.PM;
using Android.Service.Notification;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Mobile.Capture;

/// <summary>
/// Hears the phone's notifications once the user gave Teddy access (D7, #111), and hands each one to
/// <see cref="CapturedNotifications"/>, which notes its app and keeps it only when that app is switched on. Ongoing
/// notifications (a call, a download), group summaries and Teddy's own are left out. Android starts it, in Teddy's own
/// process, and only the system may bind to it (the permission).
/// </summary>
// Its name fixed: the access the user gave names it, and a new name would need it given again.
[Service(Name = "com.jhonathann.budget.BankNotificationListener", Label = "Teddy", Exported = true,
    Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE")]
[IntentFilter(["android.service.notification.NotificationListenerService"])]
[ExcludeFromCodeCoverage(Justification = "Android's notification plumbing: tried on the phone (docs/development.md); what is noted and kept is CapturedNotifications', tested in BudgetManager.Ui.Tests.")]
public sealed class BankNotificationListener : NotificationListenerService
{
    public override void OnNotificationPosted(StatusBarNotification? sbn)
    {
        if (sbn?.Notification is not { } notification || sbn.IsOngoing || sbn.PackageName is not { } app
            || app == PackageName || notification.Flags.HasFlag(NotificationFlags.GroupSummary))
        {
            return;
        }

        var extras = notification.Extras;
        var title = extras?.GetCharSequence(Notification.ExtraTitle)?.ToString();
        var text = (extras?.GetCharSequence(Notification.ExtraBigText) ?? extras?.GetCharSequence(Notification.ExtraText))?.ToString();
        var postedAt = DateTimeOffset.FromUnixTimeMilliseconds(sbn.PostTime);
        if (IPlatformApplication.Current?.Services.GetService<CapturedNotifications>() is { } captured)
        {
            _ = KeepAsync(captured, app, Label(notification, app), postedAt, title, text);
        }
    }

    private static async Task KeepAsync(CapturedNotifications captured, string app, string label, DateTimeOffset postedAt, string? title, string? text)
    {
        try
        {
            await captured.SeenAsync(app, label, postedAt, title, text);
        }
        catch (IOException)
        {
            // Not kept (the phone's storage failed): the next notification tries again.
        }
    }

    // The app's name: from the notification itself (it carries its app's info, which needs no permission to read
    // other apps), else its package name.
    private string Label(Notification notification, string app)
    {
#pragma warning disable CA1422 // the typed GetParcelable is newer than what needs no reflection here; the result is the same
        if (notification.Extras?.GetParcelable("android.appInfo") is ApplicationInfo info)
#pragma warning restore CA1422
        {
            return PackageManager?.GetApplicationLabel(info) ?? app;
        }

        return app;
    }
}
