using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;
using Teddy.Ui.Auth;
using Teddy.Ui.Movements;

namespace Teddy.Mobile;

// The window resizes for the keyboard (#136), not pans: the page (SafeAreaEdges.All, App) then keeps clear of it, so a
// form's fields scroll above it and its buttons stay in view. Panning only moved the focused field into view, hiding the
// rest (the «Agregar» buttons under the keyboard while typing the amount). MAUI sets the mode again when the window
// starts, from its own setting (App), which is the one that counts; this one covers the moment before.
// Its name is fixed (the one .NET gave it, as the phone knows it), so the launcher's icon and widgets keep finding it.
// One at a time (SingleTop): the widget and the icon's shortcut (through NewMovementRelayActivity) reach the app
// already open, in OnNewIntent, instead of opening a second one.
[Activity(Name = ActivityName, Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density,
    WindowSoftInputMode = SoftInput.AdjustResize)]
[MetaData("android.app.shortcuts", Resource = "@xml/shortcuts")]
[ExcludeFromCodeCoverage(Justification = "Android's entry point, as MAUI's template has it, and its hand-over of «Nuevo movimiento» and pairing links to the screens (NewMovementLaunch and PairingLaunch, tested in Teddy.Ui.Tests), and the bars' icons in light or dark (#212, source-checked in ShellTests); tried on the phone.")]
public class MainActivity : MauiAppCompatActivity
{
    /// <summary>The activity's name on the phone (it was .NET's own for it before, so the launcher's icon still finds it).</summary>
    public const string ActivityName = "crc6417984e63e05fd6c8.MainActivity";

    /// <summary>What the widget and the icon's shortcut ask (#126): open «Nuevo movimiento».</summary>
    public const string NewMovement = "com.jhonathann.budget.NEW_MOVEMENT";

    /// <summary>
    /// Opens Teddy asking for «Nuevo movimiento» (the widget's tap, the shortcut's relay): in its own task, which the app
    /// already open takes in <see cref="OnNewIntent"/> (single-top) without restarting.
    /// </summary>
    public static Intent NewMovementIntent(Context context) =>
        new Intent(context, typeof(MainActivity)).SetAction(NewMovement).AddFlags(ActivityFlags.NewTask);

    /// <summary>What a pairing link asks (#122): fill in its code.</summary>
    public const string Pair = "com.jhonathann.budget.PAIR";

    /// <summary>Opens Teddy with a pairing link (PairingLinkActivity), the way <see cref="NewMovementIntent"/> does.</summary>
    public static Intent PairingIntent(Context context, Android.Net.Uri? link) =>
        new Intent(context, typeof(MainActivity)).SetAction(Pair).SetData(link).AddFlags(ActivityFlags.NewTask);

    // The newest window (#142): Android may stop a closed one late, after the next has started. Cleared when it is
    // destroyed, so this never keeps a closed window in memory.
    private static MainActivity? _newest;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // A new window: the closed one's screens no longer take requests (#142). App disposes them, but Android may
        // destroy the closed window after this one starts, and the disposal ends later still: this covers that time.
        // Before base.OnCreate, which builds the new window's screens.
        Launch.ForgetScreens();
        Pairing.ForgetScreens();
        _newest = this;
        // Recreated by Android, or reopened from Recents (which replays what first opened the task): already handed over.
        // Before base.OnCreate too: asked, the window's screens start on Movimientos (App), with nothing to navigate.
        if (savedInstanceState is null && Intent?.Flags.HasFlag(ActivityFlags.LaunchedFromHistory) == false)
        {
            HandOver(Intent);
        }

        base.OnCreate(savedInstanceState);
        Window!.NavigationBarContrastEnforced = false; // the page is never under the bar: no veil over its colour (#212)
        Capture.AndroidCaptureDevice.Reconnect(); // a stopped app's listener stays disconnected until asked (D7)
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandOver(intent);
    }

    // Light or dark while open (#212): the bars' icons (time, battery, gestures) go with the page behind them. MAUI sets
    // them only when the window is made.
    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        var light = (newConfig.UiMode & UiMode.NightMask) != UiMode.NightYes;
        var bars = WindowCompat.GetInsetsController(Window!, Window!.DecorView)!; // null only without a window
        bars.AppearanceLightStatusBars = light;
        bars.AppearanceLightNavigationBars = light;
    }

    // Leaving Teddy drops a request not acted on yet (not signed in, no connection, Movimientos still loading), so it
    // never opens the form later out of nowhere; a closed window stopped late leaves the new one's request alone.
    protected override void OnStop()
    {
        base.OnStop();
        if (_newest == this)
        {
            Launch.Drop();
            Pairing.Drop();
        }
    }

    protected override void OnDestroy()
    {
        if (_newest == this)
        {
            _newest = null;
        }

        base.OnDestroy();
    }

    // The screens take «Nuevo movimiento» once signed in (NewMovementFromOutside), as they take the + button, and a
    // pairing link at once (PairDevice, or PairingFromOutside when signed in already).
    private static void HandOver(Intent? intent)
    {
        switch (intent?.Action)
        {
            case NewMovement:
                Launch.Ask();
                break;
            case Pair:
                Pairing.Open(intent.DataString);
                break;
        }
    }

    private static NewMovementLaunch Launch => IPlatformApplication.Current!.Services.GetRequiredService<NewMovementLaunch>();

    private static PairingLaunch Pairing => IPlatformApplication.Current!.Services.GetRequiredService<PairingLaunch>();
}
