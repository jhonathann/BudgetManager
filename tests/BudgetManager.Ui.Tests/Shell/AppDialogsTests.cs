using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// How the app's dialogs close (#142, AppDialogs and AppDialogProvider): on leaving the page, cancelled; not when only
/// the address's query changes, even as the first change after the app starts, which MudBlazor's own rule took for
/// leaving.
/// </summary>
public class AppDialogsTests : UiTestContext
{
    [Fact]
    public async Task Leaving_the_page_closes_a_dialog_as_cancelled()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/budget?mes=2026-12");
        var provider = Render<AppDialogProvider>();
        var answer = provider.InvokeAsync(() => Services.GetRequiredService<IDialogService>().AskAsync<Nothing>(new DialogParameters()));
        provider.WaitForAssertion(() => provider.Find(".mud-dialog"));

        await provider.InvokeAsync(() => navigation.NavigateTo("/movements"));

        Assert.True((await answer.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken))!.Canceled); // never read as a confirmation
        provider.WaitForAssertion(() => Assert.Empty(provider.FindAll(".mud-dialog")));
    }

    [Fact]
    public async Task A_change_of_only_the_query_keeps_a_dialog_open_even_as_the_first_change()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/movements?mes=2026-12");
        var provider = Render<AppDialogProvider>();
        _ = provider.InvokeAsync(() => Services.GetRequiredService<IDialogService>().AskAsync<Nothing>(new DialogParameters()));
        provider.WaitForAssertion(() => provider.Find(".mud-dialog"));

        await provider.InvokeAsync(() => navigation.NavigateTo("/movements?mes=2026-11", replace: true));

        Assert.Single(provider.FindAll(".mud-dialog"));
    }

    [Fact]
    public async Task MudBlazor_still_closes_its_own_dialogs_on_the_first_change_of_only_the_query()
    {
        // The reason for AppDialogs. When this fails, MudBlazor has fixed it: AppDialogs' opt-out, AppDialogProvider and
        // the source check in ShellTests can go (D28).
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/movements?mes=2026-12");
        var provider = Render<MudDialogProvider>();
        _ = provider.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowAsync<Nothing>());
        provider.WaitForAssertion(() => provider.Find(".mud-dialog"));

        await provider.InvokeAsync(() => navigation.NavigateTo("/movements?mes=2026-11", replace: true));

        Assert.True(provider.FindAll(".mud-dialog").Count == 0, "MudBlazor no longer closes dialogs on the first query-only change: #142's workaround (AppDialogs) may go.");
    }

    // A dialog with nothing in it.
    private sealed class Nothing : ComponentBase;
}
