using System.Text.RegularExpressions;
using BudgetManager.Infrastructure.Categories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The app's frame in a real browser (#91): budget.css shows the sidebar on wide screens and the bottom tabs under
/// 860px, which bUnit (no CSS) can't see. Phone sizes are a phone's (390 × 844).
/// </summary>
public sealed class ShellLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task A_wide_screen_has_the_sidebar_and_the_refresh_button_and_no_bottom_tabs()
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(1280, 800);

        await Expect(tab.Locator(".shell-sidebar")).ToBeVisibleAsync();
        await Expect(tab.Locator(".shell-tabbar")).ToBeHiddenAsync();
        await Expect(tab.GetByRole(AriaRole.Button, new() { Name = "Actualizar" })).ToBeVisibleAsync();
        Assert.Equal(1, await tab.GetByRole(AriaRole.Navigation, new() { Name = "Principal" }).CountAsync()); // the hidden one isn't announced
    }

    [BrowserFact]
    public async Task The_tab_and_the_installed_app_are_teddy_with_its_icon()
    {
        var tab = await PairAnaAsync();

        await Expect(tab).ToHaveTitleAsync("Inicio · Teddy");
        var manifest = await (await tab.APIRequest.GetAsync("manifest.webmanifest")).JsonAsync();
        Assert.Equal(("Teddy", "Teddy"), (manifest!.Value.GetProperty("name").GetString(), manifest.Value.GetProperty("short_name").GetString()));
        var icons = manifest.Value.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("src").GetString()!).ToList();
        Assert.Contains("icon-maskable-512.png", icons);
        var linked = await tab.Locator("link[rel=icon], link[rel=apple-touch-icon]").EvaluateAllAsync<string[]>("ls => ls.map(l => l.getAttribute('href'))");
        foreach (var icon in icons.Concat(linked).Append("_content/BudgetManager.Ui/teddy-96.png")) // each one is served, as a PNG
        {
            var response = await tab.APIRequest.GetAsync(icon);
            Assert.True(response.Ok, icon);
            Assert.Equal("image/png", response.Headers["content-type"]);
        }

        Assert.True(await tab.Locator(".shell-logo img").EvaluateAsync<bool>("i => i.complete && i.naturalWidth === 96")); // the sidebar's, loaded
    }

    [BrowserFact]
    public async Task A_phone_has_the_bottom_tabs_and_no_sidebar_nor_refresh_button()
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);

        await Expect(tab.Locator(".shell-tabbar")).ToBeVisibleAsync();
        await Expect(tab.Locator(".shell-sidebar")).ToBeHiddenAsync();
        await Expect(tab.GetByRole(AriaRole.Button, new() { Name = "Actualizar" })).ToBeHiddenAsync();
        var bar = await tab.Locator(".shell-tabbar").BoundingBoxAsync();
        Assert.Equal(844, bar!.Y + bar.Height, precision: 0); // at the bottom
        Assert.True(await TouchSizeAsync(tab.GetByRole(AriaRole.Link, new() { Name = "Movimientos" })) >= 44);
    }

    [BrowserFact]
    public async Task On_a_phone_mas_opens_a_sheet_at_the_bottom_with_the_other_screens()
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);

        await tab.GetByRole(AriaRole.Button, new() { Name = "Más" }).ClickAsync();

        var sheet = tab.GetByRole(AriaRole.Dialog);
        await Expect(sheet.GetByRole(AriaRole.Link, new() { Name = "Categorías" })).ToBeVisibleAsync();
        Assert.Equal(844, await SettledBottomAsync(sheet), precision: 0); // MudBlazor slides it in
        await tab.Keyboard.PressAsync("Escape");
        await Expect(sheet).ToBeHiddenAsync();
    }

    [BrowserFact]
    public async Task On_a_phone_picking_a_screen_in_mas_goes_there_and_closes_the_sheet()
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);
        await tab.GetByRole(AriaRole.Button, new() { Name = "Más" }).ClickAsync();

        await tab.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Link, new() { Name = "Categorías" }).ClickAsync();

        await Expect(tab.GetByRole(AriaRole.Heading, new() { Name = "Categorías", Level = 1 })).ToBeVisibleAsync();
        await Expect(tab.GetByRole(AriaRole.Dialog)).ToBeHiddenAsync();
        Assert.EndsWith("/categories", tab.Url, StringComparison.Ordinal);
    }

    [BrowserFact]
    public async Task On_a_phone_a_row_s_menu_opens_above_the_bottom_tabs()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);
        await tab.GotoAsync("/categories");

        // By its label: inside the panel's header (itself a button) it isn't in the accessibility tree (Categorías, #91 PR 8).
        await tab.Locator("button[aria-label='Acciones de «Viajes»']").ClickAsync();

        var menu = tab.Locator(".mud-popover-open");
        await Expect(menu).ToBeVisibleAsync();
        var above = await menu.EvaluateAsync<bool>(
            "m => Number(getComputedStyle(m).zIndex) > Number(getComputedStyle(document.querySelector('.shell-tabbar')).zIndex)");
        Assert.True(above);
    }

    [BrowserFact]
    public async Task On_a_phone_plus_opens_a_new_movement_on_movimientos()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);

        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento" }).ClickAsync();

        await Expect(tab.GetByRole(AriaRole.Dialog)).ToContainTextAsync("Nuevo movimiento");
        Assert.Matches(@"/movements\?mes=\d{4}-\d{2}$", tab.Url);
    }

    [BrowserFact]
    public async Task The_month_picked_stays_in_the_address_through_a_reload()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/income?mes=2026-10");
        // Before a screen's first load, its header already names the month asked for: wait for the load itself.
        await Expect(tab.GetByText("No hay ingresos en este mes. Agrega uno con «Nuevo ingreso».")).ToBeVisibleAsync(); // its first load is done

        // The address is what's under test, and it gets the month only once that month has loaded.
        await tab.GetByRole(AriaRole.Button, new() { Name = "Mes anterior" }).ClickAsync();
        await Expect(tab).ToHaveURLAsync(new Regex("mes=2026-09"));
        await tab.ReloadAsync();

        await Expect(tab.GetByRole(AriaRole.Heading, new() { Name = "Septiembre de 2026" })).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task On_a_phone_editing_the_budget_pins_its_buttons_in_place_of_the_tabs()
    {
        await using (var scope = App.Services.CreateAsyncScope()) // enough categories (made up) for a list taller than the phone
        {
            var tree = scope.ServiceProvider.GetRequiredService<CategoryTree>();
            foreach (var name in new[] { "Comida", "Hogar", "Viajes", "Salud", "Ocio", "Ahorro", "Regalos", "Mascotas" })
            {
                await tree.AddCategoryAsync(new(name, 0m), Ct);
            }
        }

        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(390, 844);
        await tab.GotoAsync("/budget");
        await Expect(tab.Locator(".shell-tabbar")).ToBeVisibleAsync();

        await tab.Locator(".edit-budget").ClickAsync();

        await Expect(tab.Locator(".shell-tabbar")).ToBeHiddenAsync();
        var save = tab.Locator(".budget-save");
        await Expect(save).ToBeInViewportAsync(); // pinned to the bottom, however long the list
        Assert.True((await save.BoundingBoxAsync())!.Y > 844 - 100);

        // A save that fails shows its error with the buttons, and the page still scrolls clear of the taller bar.
        await tab.RouteAsync("**/api/allocations/**", route => route.Request.Method == "PUT" ? route.FulfillAsync(new() { Status = 500 }) : route.ContinueAsync());
        await save.ClickAsync();
        await Expect(tab.Locator(".pinned-actions .general-error")).ToBeVisibleAsync();
        await tab.EvaluateAsync("() => window.scrollTo(0, document.body.scrollHeight)");
        var total = (await tab.Locator(".budget-total-row").BoundingBoxAsync())!;
        var bar = (await tab.Locator(".pinned-actions").BoundingBoxAsync())!;
        Assert.True(total.Y + total.Height <= bar.Y, $"The total line ends at {total.Y + total.Height}, under the pinned bar at {bar.Y}.");
        await tab.Locator(".budget-cancel").ClickAsync();
        await Expect(tab.Locator(".shell-tabbar")).ToBeVisibleAsync(); // the tabs come back
    }

    // Where an element's bottom edge ends up once it stops moving (an opening animation).
    private static async Task<double> SettledBottomAsync(ILocator target)
    {
        var last = -1d;
        for (var i = 0; i < 30; i++)
        {
            var box = (await target.BoundingBoxAsync())!;
            var bottom = box.Y + box.Height;
            if (Math.Abs(bottom - last) < 0.5)
            {
                return bottom;
            }

            last = bottom;
            await Task.Delay(100);
        }

        return last;
    }

    private static async Task<double> TouchSizeAsync(ILocator target) => (await target.BoundingBoxAsync())!.Height;
}
