using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// «Nuevo movimiento» asked from outside the screens (#126: the Android app's widget and icon shortcut): kept until the
/// signed-in screens take it, then the same as the + button.
/// </summary>
public partial class MovementsPageTests
{
    private NewMovementLaunch Launch => Services.GetRequiredService<NewMovementLaunch>();

    private static void FormOpens(IRenderedComponent<Routes> page) =>
        page.WaitForAssertion(() => Assert.Contains("Nuevo movimiento", page.Find(".mud-dialog-title").TextContent, StringComparison.Ordinal));

    [Fact]
    public void Asked_while_the_app_starts_it_opens_the_form_once_signed_in()
    {
        Launch.Ask(); // the app opened from the widget: before the screens exist
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");

        var page = Render<Routes>();

        FormOpens(page);
        Assert.EndsWith("/movements?mes=2026-12", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asked_while_another_screen_shows_it_opens_the_form_from_any_thread()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/budget");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));

        await Task.Run(Launch.Ask, Xunit.TestContext.Current.CancellationToken); // Android hands it over off the screens' thread

        FormOpens(page);
    }

    [Fact]
    public void Asked_twice_before_it_is_taken_it_is_one_form()
    {
        Launch.Ask();
        Launch.Ask();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");

        var page = Render<Routes>();

        FormOpens(page);
        Assert.Single(page.FindAll(".mud-dialog"));
        Assert.False(Launch.Take()); // taken
    }

    [Fact]
    public void Asked_on_a_device_not_paired_it_waits_for_the_device_to_sign_in()
    {
        SignIn.SetResult(new AuthResult(401));
        Launch.Ask();
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", page.Find("h1").TextContent));

        Assert.True(Launch.Take()); // still there: nothing showed the form
    }

    [Fact]
    public async Task Closed_screens_no_longer_take_it()
    {
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        await DisposeComponentsAsync();

        Launch.Ask();

        Assert.True(Launch.Take()); // left for the screens that open next
    }
}
