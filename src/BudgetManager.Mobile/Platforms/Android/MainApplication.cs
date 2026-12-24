using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Runtime;

namespace BudgetManager.Mobile;

[Application]
[ExcludeFromCodeCoverage(Justification = "Android's entry point, as MAUI's template has it.")]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
