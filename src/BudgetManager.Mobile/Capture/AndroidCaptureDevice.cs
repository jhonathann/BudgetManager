using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Content.PM;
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
    private static int _reconnecting;

    private static Context Context => Android.App.Application.Context;

    private static ComponentName Listener => new(Context, Java.Lang.Class.FromType(typeof(BankNotificationListener)));

    public bool Available => true;

    public bool HasAccess => Given;

    private static bool Given => NotificationManagerCompat.GetEnabledListenerPackages(Context)?.Contains(Context.PackageName!) ?? false;

    /// <summary>
    /// Has Android connect the listener again when Teddy starts with access given and it is still disconnected a moment
    /// later: a stopped app (force-stopped, or killed by the phone, as Xiaomi does from Recents) stays disconnected, and
    /// would miss every notification. Asking for a rebind isn't enough there; turning the listener off and on, for
    /// Android a change of the app, is. One at a time (two quick starts don't toggle twice).
    /// </summary>
    public static void Reconnect()
    {
        if (!Given || Interlocked.Exchange(ref _reconnecting, 1) == 1)
        {
            return;
        }

        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
        {
            try
            {
                if (!BankNotificationListener.Connected)
                {
                    Context.PackageManager!.SetComponentEnabledSetting(Listener, ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
                    Context.PackageManager.SetComponentEnabledSetting(Listener, ComponentEnabledState.Default, ComponentEnableOption.DontKillApp);
                }
            }
            catch (Java.Lang.Exception)
            {
                // Not reconnected: the next start tries again (or the user turns access off and on).
            }
            finally
            {
                Interlocked.Exchange(ref _reconnecting, 0);
            }
        }, TaskScheduler.Default);
    }

    public void AskForAccess()
    {
        // Straight to Teddy's own switch where the phone has it; else the list of apps with notification access.
        var own = new Intent(Android.Provider.Settings.ActionNotificationListenerDetailSettings)
            .PutExtra(Android.Provider.Settings.ExtraNotificationListenerComponentName, Listener.FlattenToString())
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
