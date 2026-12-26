using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// «Nuevo movimiento» asked from outside the screens (#126: the Android app's widget and icon shortcut): kept until the
/// signed-in screens take it, then the same as the + button; never over an open dialog, and dropped on leaving the app.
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
        var plus = Services.GetRequiredService<NewMovementShortcut>();
        plus.Ask();
        Launch.Drop();

        Assert.False(Launch.Take()); // dropped, as the app left the front
        Launch.Ask();
        Assert.True(Launch.Take()); // left for the screens that open next
        Assert.True(plus.Take()); // nothing listens for the app leaving any more
    }

    [Fact]
    public void Dropped_before_the_screens_take_it_it_opens_nothing()
    {
        Launch.Ask();
        Launch.Drop(); // the app left the front before it signed in
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/");

        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));

        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Equal("/", new Uri(navigation.Uri).AbsolutePath);
    }

    [Fact]
    public async Task Asked_over_an_open_movement_form_it_opens_no_second_one_and_is_dropped()
    {
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        page.Find(".shell-fab").Click();
        FormOpens(page);

        await page.InvokeAsync(Launch.Ask);

        Assert.Single(page.FindAll(".mud-dialog"));
        Assert.False(Launch.Take()); // dropped, not kept for later
    }

    [Fact]
    public async Task Asked_over_another_screens_dialog_it_leaves_it_open_then_once_closed_it_opens_the_form()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/budget");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        var dialogs = Services.GetRequiredService<IDialogService>();
        var answer = page.InvokeAsync(() => dialogs.ShowMessageBoxAsync("Otro diálogo", "Algo que decidir.", yesText: "Entendido"));
        page.WaitForAssertion(() => page.Find(".mud-dialog"));

        await page.InvokeAsync(Launch.Ask);

        Assert.Equal("/budget", new Uri(navigation.Uri).AbsolutePath); // not taken away from it
        Assert.Contains("Otro diálogo", page.Find(".mud-dialog-title").TextContent, StringComparison.Ordinal);
        Assert.False(Launch.Take());

        page.Find(".mud-dialog-actions button").Click();
        await answer;
        await page.InvokeAsync(Launch.Ask);

        FormOpens(page); // its closing was noticed
    }

    [Fact]
    public async Task Leaving_the_app_while_movimientos_loads_drops_it_so_no_form_opens_later()
    {
        var load = Api.Hold(MonthPath("2026-12"));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        await page.InvokeAsync(Launch.Ask); // taken: Movimientos opens and waits for its month
        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));

        await page.InvokeAsync(Launch.Drop); // the app left the front, before the month ends loading
        load.SetResult();

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Assert.Throws<Bunit.Extensions.WaitForHelpers.WaitForFailedException>(() => // nor a moment later
            page.WaitForState(() => page.FindAll(".mud-dialog").Count > 0, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Asked_twice_at_once_on_movimientos_it_is_one_form()
    {
        var page = Open(); // on view, loaded
        var plus = Services.GetRequiredService<NewMovementShortcut>();

        await page.InvokeAsync(() => // the second while the first is opening its form
        {
            plus.Ask();
            plus.Ask();
        });

        FormOpens(page);
        Assert.Single(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public async Task Leaving_the_app_while_movimientos_catches_up_drops_it_and_asked_again_meanwhile_it_is_one_form()
    {
        var january = Api.Hold(MonthPath("2027-01"));
        Api.Answer(MonthPath("2027-01"), new MovementMonthResponse(new(2027, 1, 1), 0m, [], []));
        var page = Open(); // December, left open
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));
        var plus = Services.GetRequiredService<NewMovementShortcut>();
        await page.InvokeAsync(plus.Ask); // it catches up first: January waits
        await page.InvokeAsync(plus.Ask); // asked again meanwhile

        await page.InvokeAsync(Launch.Drop); // the app left the front, before the month ends loading
        january.SetResult();

        page.WaitForAssertion(() => Assert.Equal("Enero de 2027", page.Find(".month").TextContent));
        Assert.Throws<Bunit.Extensions.WaitForHelpers.WaitForFailedException>(() => // nor a moment later
            page.WaitForState(() => page.FindAll(".mud-dialog").Count > 0, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Asked_after_the_screens_are_forgotten_it_waits_for_the_next_ones()
    {
        var closed = Render<Routes>(); // a closed window's screens, still in memory (#142)
        closed.WaitForAssertion(() => closed.Find(".shell-fab"));

        Launch.ForgetScreens(); // the window was made again
        Launch.Ask(); // the widget, before the new window's screens exist

        Assert.Throws<Bunit.Extensions.WaitForHelpers.WaitForFailedException>(() => // the old ones don't open it, at once or later
            closed.WaitForState(() => closed.FindAll(".mud-dialog").Count > 0, TimeSpan.FromSeconds(1)));
        Assert.True(Launch.Take()); // left for the new window's screens
    }

    [Fact]
    public void After_the_screens_are_forgotten_leaving_the_app_no_longer_reaches_them()
    {
        var closed = Render<Routes>();
        closed.WaitForAssertion(() => closed.Find(".shell-fab"));
        var plus = Services.GetRequiredService<NewMovementShortcut>();

        Launch.ForgetScreens();
        plus.Ask();
        Launch.Drop();

        Assert.True(plus.Take()); // the old screens didn't drop it
    }

    [Fact]
    public async Task Screens_that_start_after_the_others_are_forgotten_take_what_is_asked()
    {
        Launch.ForgetScreens(); // the window made again, before its screens start
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));

        await page.InvokeAsync(Launch.Ask); // the widget, with the new window on view

        FormOpens(page);
    }

    [Fact]
    public void Asked_it_is_waiting_until_taken_and_dropped_it_is_not()
    {
        Assert.False(Launch.Waiting);

        Launch.Ask(); // the Android app then opens on Movimientos
        Assert.True(Launch.Waiting);
        Assert.True(Launch.Waiting); // reading it doesn't take it

        Assert.True(Launch.Take());
        Assert.False(Launch.Waiting);
        Launch.Ask();
        Launch.Drop();
        Assert.False(Launch.Waiting);
    }

    [Fact]
    public void A_form_stays_open_when_only_the_month_in_the_address_changes_even_as_the_first_change()
    {
        // #142: MudBlazor took the first address change after the app started for leaving the page, and closed the form;
        // here the app starts on an address with its month (as the Android app opened by the widget), so nothing changed
        // it before the form opened.
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/movements?mes=2026-12");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".movement-toolbar, .empty")));
        page.Find(".shell-fab").Click();
        FormOpens(page);

        page.InvokeAsync(() => navigation.NavigateTo("/movements?mes=2026-11", replace: true)); // e.g. «Agregar otro» into November

        FormOpens(page);
        Assert.Single(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void Leaving_the_screen_closes_its_form()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/movements?mes=2026-12");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".movement-toolbar, .empty")));
        page.Find(".shell-fab").Click();
        FormOpens(page);

        page.InvokeAsync(() => navigation.NavigateTo("/budget")); // Back, on a phone

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
    }
}
