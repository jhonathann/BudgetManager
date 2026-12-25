using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content.PM;
using Android.Views;

namespace BudgetManager.Mobile;

// The window resizes for the keyboard (#136), not pans: the page (SafeAreaEdges.All, App) then keeps clear of it, so a
// form's fields scroll above it and its buttons stay in view. Panning only moved the focused field into view, hiding the
// rest (the «Agregar» buttons under the keyboard while typing the amount). MAUI sets the mode again when the window
// starts, from its own setting (App), which is the one that counts; this one covers the moment before.
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density,
    WindowSoftInputMode = SoftInput.AdjustResize)]
[ExcludeFromCodeCoverage(Justification = "Android's entry point, as MAUI's template has it.")]
public class MainActivity : MauiAppCompatActivity;
