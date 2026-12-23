using BudgetManager.Infrastructure.Categories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The parts of the look that only a browser applies (#91, budget.css): bUnit renders no CSS, and budget.css wins over
/// MudBlazor's own rules by naming its classes, so each check is on the app's own screens: a MudBlazor update that
/// renames a class or changes a control's markup fails here.
/// </summary>
public sealed class ThemeTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string FocusRing = "rgb(182, 156, 255)"; // --primary-focus
    private const string PrimaryText = "rgb(196, 176, 255)"; // --primary-text
    private const string PrimaryTextStrong = "rgb(212, 197, 255)"; // --primary-text-strong
    private const string PrimaryBorder = "rgb(155, 123, 255)"; // --primary-border
    private const string Placeholder = "rgb(122, 143, 125)"; // --text-placeholder

    // The focused element's outline, or (for a switch or radio, whose input is invisible) its round button's.
    private const string Outline =
        """
        () => {
            const e = document.activeElement, ring = e.matches('input') ? e.closest('.segmented .mud-radio') ?? e.closest('.mud-icon-button') ?? e : e;
            const s = getComputedStyle(ring);
            return [e.tagName, e.getAttribute('type') ?? '', e.textContent.trim(), s.outlineStyle, s.outlineColor];
        }
        """;

    [BrowserFact]
    public async Task Keyboard_focus_shows_the_ring_on_buttons_and_links()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/no-such-screen");
        await Expect(tab.GetByRole(AriaRole.Link, new() { Name = "Volver al inicio" })).ToBeVisibleAsync();

        Assert.Equal(("solid", FocusRing), await TabToAsync(tab, f => f[0] == "BUTTON"));
        Assert.Equal(("solid", FocusRing), await TabToAsync(tab, f => f[0] == "A" && f[2] == "Volver al inicio"));
    }

    [BrowserFact]
    public async Task Keyboard_focus_shows_the_ring_on_switches_and_panel_headers()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await Expect(tab.GetByText("Viajes")).ToBeVisibleAsync();

        Assert.Equal(("solid", FocusRing), await TabToAsync(tab, f => f[2].StartsWith("Viajes", StringComparison.Ordinal)));
        Assert.Equal(("solid", FocusRing), await TabToAsync(tab, f => f[1] == "checkbox")); // «Mostrar archivadas»
    }

    [BrowserFact]
    public async Task Keyboard_focus_shows_the_ring_on_radio_buttons()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/movements");
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
        await Expect(tab.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();

        Assert.Equal(("solid", FocusRing), await TabToAsync(tab, f => f[1] == "radio")); // «Compra» / «Devolución», drawn as a segmented choice: the ring is on its pill
    }

    [BrowserFact]
    public async Task Links_and_the_current_screen_in_the_sidebar_read_in_the_lighter_purples()
    {
        var tab = await PairAnaAsync();
        await Expect(tab.Locator(".shell-sidebar a[aria-current='page']")).ToHaveCSSAsync("color", PrimaryTextStrong); // Inicio

        await tab.GotoAsync("/no-such-screen");
        await Expect(tab.GetByRole(AriaRole.Link, new() { Name = "Volver al inicio" })).ToHaveCSSAsync("color", PrimaryText);
    }

    [BrowserFact]
    public async Task A_focused_outlined_field_shows_its_border_and_label_in_the_lighter_purples()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/members");
        var name = tab.GetByLabel("Nuevo miembro");
        await name.FocusAsync();

        // MudBlazor eases the border's colour in: the assertions wait for it.
        await Expect(Field(name).Locator(".mud-input-outlined-border")).ToHaveCSSAsync("border-top-color", PrimaryBorder);
        await Expect(Field(name).Locator("label")).ToHaveCSSAsync("color", PrimaryText);
    }

    [BrowserFact]
    public async Task A_focused_text_field_is_underlined_in_the_lighter_purple()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/categories");
        await tab.GetByRole(AriaRole.Button, new() { Name = "Categoría", Exact = true }).ClickAsync();
        var balance = tab.GetByRole(AriaRole.Dialog).GetByLabel("Saldo inicial"); // not required, so not red
        await balance.FocusAsync();

        var underline = await Field(balance).Locator(".mud-input-underline")
            .EvaluateAsync<string>("e => getComputedStyle(e, '::after').borderBottomColor");

        Assert.Equal(PrimaryBorder, underline);
    }

    [BrowserFact]
    public async Task Placeholders_read_on_the_page()
    {
        var tab = await Screens.OpenAsync(Context); // the pairing screen: its code field shows an example
        var code = tab.GetByLabel("Código");
        await Expect(code).ToBeVisibleAsync();

        var placeholder = await code.EvaluateAsync<string[]>(
            "e => [getComputedStyle(e, '::placeholder').color, getComputedStyle(e, '::placeholder').opacity]");

        Assert.Equal([Placeholder, "1"], placeholder);
    }

    [BrowserFact]
    public async Task With_reduced_motion_transitions_stop_but_spinners_still_turn()
    {
        var tab = await PairAnaAsync();
        await tab.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });

        // A spinner shows only while a screen loads, so these are made as MudBlazor renders them; MudBlazor's own
        // rules turn a spinner forever, so a renamed class fails here too.
        var styles = await tab.EvaluateAsync<string[]>(
            """
            () => {
                const host = document.createElement('div');
                host.innerHTML = '<div class="mud-progress-circular mud-progress-indeterminate"></div>' +
                    '<button class="mud-button-root mud-button"></button>';
                document.body.append(host);
                const [spinner, button] = host.children;
                return [getComputedStyle(spinner).animationIterationCount, getComputedStyle(button).transitionDuration];
            }
            """);

        Assert.Equal(["infinite", "1e-05s"], styles);
    }

    private static ILocator Field(ILocator input) => input.Locator("xpath=ancestor::div[contains(@class, 'mud-input-control')][1]");

    // Presses Tab until the focused element matches (its tag, type, text), and returns the outline that marks it.
    private static async Task<(string Style, string Color)> TabToAsync(IPage tab, Func<string[], bool> focusedOn)
    {
        for (var i = 0; i < 40; i++)
        {
            await tab.Keyboard.PressAsync("Tab");
            var focused = await tab.EvaluateAsync<string[]>(Outline);
            if (focusedOn(focused))
            {
                return (focused[3], focused[4]);
            }
        }

        throw new InvalidOperationException("Tab never reached the element");
    }

    // A category with a concept and a rubro (made up): Categorías shows a panel, and a movement can be logged.
    private async Task AddRubroAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var tree = scope.ServiceProvider.GetRequiredService<CategoryTree>();
        var category = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        var concept = await tree.AddConceptAsync(category.Id, "Transporte", Ct);
        await tree.AddRubroAsync(concept.Id, "Bus", Ct);
    }
}
