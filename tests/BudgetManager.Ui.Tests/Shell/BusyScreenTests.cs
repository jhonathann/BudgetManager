using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// What a request from outside the screens (#126) must not take the screen away from, on its own: the screens' tests
/// cover what that request then does.
/// </summary>
public class BusyScreenTests : UiTestContext
{
    [Fact]
    public async Task A_dialog_keeps_it_busy_until_it_closes_whichever_screens_show_meanwhile()
    {
        var dialogs = Render<MudDialogProvider>(); // above the screens (Routes): no frame, no screen
        var screen = Services.GetRequiredService<BusyScreen>();
        Assert.False(screen.IsBusy);

        var answer = dialogs.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowMessageBoxAsync("Otro diálogo", "Algo que decidir.", yesText: "Entendido"));
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog"));
        Assert.True(screen.IsBusy);

        dialogs.Find(".mud-dialog-actions button").Click();
        await answer;
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public void Held_it_is_busy_until_each_hold_is_released()
    {
        var screen = Services.GetRequiredService<BusyScreen>();

        screen.Hold();
        screen.Hold();
        screen.Release();
        Assert.True(screen.IsBusy);

        screen.Release();
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public void Once_its_container_ends_it_no_longer_watches_the_dialogs()
    {
        var dialogs = Render<MudDialogProvider>();
        var screen = Services.GetRequiredService<BusyScreen>();
        screen.Dispose();

        _ = dialogs.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowMessageBoxAsync("Otro diálogo", "Algo que decidir."));
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog"));

        Assert.False(screen.IsBusy);
    }
}
