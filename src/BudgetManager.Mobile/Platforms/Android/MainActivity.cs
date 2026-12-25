using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using BudgetManager.Ui.Movements;

namespace BudgetManager.Mobile;

// The window resizes for the keyboard (#136), not pans: the page (SafeAreaEdges.All, App) then keeps clear of it, so a
// form's fields scroll above it and its buttons stay in view. Panning only moved the focused field into view, hiding the
// rest (the «Agregar» buttons under the keyboard while typing the amount). MAUI sets the mode again when the window
// starts, from its own setting (App), which is the one that counts; this one covers the moment before.
// Its name is fixed (the one .NET gives it, as the phone knows it): the icon's shortcut names it (Resources/xml/shortcuts.xml).
// One at a time (SingleTop): the widget and the shortcut reach the app already open instead of opening a second one.
[Activity(Name = ActivityName, Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density,
    WindowSoftInputMode = SoftInput.AdjustResize)]
[MetaData("android.app.shortcuts", Resource = "@xml/shortcuts")]
[ExcludeFromCodeCoverage(Justification = "Android's entry point, as MAUI's template has it, and its hand-over of «Nuevo movimiento» to the screens (NewMovementLaunch, tested in BudgetManager.Ui.Tests); tried on the phone.")]
public class MainActivity : MauiAppCompatActivity
{
    /// <summary>The activity's name on the phone (it was .NET's own for it before, so the launcher's icons still find it).</summary>
    public const string ActivityName = "crc6417984e63e05fd6c8.MainActivity";

    /// <summary>What the widget and the icon's shortcut ask (#126): open «Nuevo movimiento».</summary>
    public const string NewMovement = "com.jhonathann.budget.NEW_MOVEMENT";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (savedInstanceState is null) // recreated by Android: what opened it was already handed over
        {
            HandOver(Intent);
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandOver(intent);
    }

    // The screens take it once signed in (MainLayout), as they take the + button.
    private static void HandOver(Intent? intent)
    {
        if (intent?.Action == NewMovement)
        {
            IPlatformApplication.Current?.Services.GetService<NewMovementLaunch>()?.Ask();
        }
    }
}
