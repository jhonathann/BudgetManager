using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests;

/// <summary>A bUnit context with the services the screens get in the app (AddBudgetUi).</summary>
public abstract class UiTestContext : BunitContext
{
    protected UiTestContext()
    {
        // MudBlazor calls JavaScript (popovers, scroll, resize); these tests check what is rendered, not those calls.
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBudgetUi();
    }
}
