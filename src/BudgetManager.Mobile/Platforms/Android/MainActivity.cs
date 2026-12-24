using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content.PM;

namespace BudgetManager.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[ExcludeFromCodeCoverage(Justification = "Android's entry point, as MAUI's template has it.")]
public class MainActivity : MauiAppCompatActivity;
