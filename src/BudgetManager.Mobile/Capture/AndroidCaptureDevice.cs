using System.Diagnostics.CodeAnalysis;
using Android.Content;
using AndroidX.Core.App;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Mobile.Capture;

/// <summary>
/// Notification access on the phone (D7, #111): given by the user in the phone's settings, for
/// <see cref="BankNotificationListener"/>.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's settings: tried on the phone (docs/development.md); what the screen does with it is tested in BudgetManager.Ui.Tests.")]
internal sealed class AndroidCaptureDevice : ICaptureDevice
{
    private static Context Context => Android.App.Application.Context;

    public bool Available => true;

    public bool HasAccess => NotificationManagerCompat.GetEnabledListenerPackages(Context)?.Contains(Context.PackageName!) ?? false;

    public void AskForAccess()
    {
        // Straight to Teddy's own switch where the phone has it; else the list of apps with notification access.
        var listener = new ComponentName(Context, Java.Lang.Class.FromType(typeof(BankNotificationListener))).FlattenToString();
        var own = new Intent(Android.Provider.Settings.ActionNotificationListenerDetailSettings)
            .PutExtra(Android.Provider.Settings.ExtraNotificationListenerComponentName, listener)
            .AddFlags(ActivityFlags.NewTask);
        try
        {
            Context.StartActivity(own);
        }
        catch (ActivityNotFoundException)
        {
            Context.StartActivity(new Intent(Android.Provider.Settings.ActionNotificationListenerSettings).AddFlags(ActivityFlags.NewTask));
        }
    }
}
