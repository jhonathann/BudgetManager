using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Teddy.Infrastructure.Categories;
using static Microsoft.Playwright.Assertions;

namespace Teddy.Browser.Tests;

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
    public async Task The_app_turns_light_and_dark_with_the_device_without_losing_what_is_being_typed()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/members");
        var name = tab.GetByLabel("Nuevo miembro");
        await name.FillAsync("Luis");
        await Expect(tab.Locator("body")).ToHaveCSSAsync("background-color", "rgb(7, 18, 10)");

        await tab.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }); // as a phone does in the morning

        await Expect(tab.Locator("body")).ToHaveCSSAsync("background-color", "rgb(239, 245, 240)"); // budget.css's own colours
        await Expect(tab.Locator(".shell-sidebar")).ToHaveCSSAsync("background-color", "rgb(255, 255, 255)"); // MudBlazor's
        await Expect(tab.Locator(".family-avatar").First).ToHaveCSSAsync("color", "rgb(30, 119, 44)"); // Ana's green, darker
        await Expect(name).ToHaveValueAsync("Luis");
        await tab.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Expect(tab.Locator(".shell-sidebar")).ToHaveCSSAsync("background-color", "rgb(10, 23, 13)");
        await Expect(tab.Locator(".family-avatar").First).ToHaveCSSAsync("color", "rgb(91, 212, 106)");
    }

    [BrowserFact]
    public async Task In_the_light_theme_the_brand_card_stays_dark_green_with_the_dark_theme_s_text()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await tab.GotoAsync("/budget");

        var card = tab.Locator(".hero-card");
        await Expect(card).ToHaveCSSAsync("background-color", "rgb(20, 83, 45)");
        await Expect(card).ToHaveCSSAsync("color", "rgb(232, 240, 235)"); // what text without a colour of its own takes
        await Expect(card.Locator(".stat-amount")).ToHaveCSSAsync("color", "rgb(232, 240, 235)");
    }

    [BrowserFact]
    public async Task Links_and_the_current_screen_in_the_sidebar_read_in_the_lighter_purples()
    {
        var tab = await PairAnaAsync();
        await Expect(tab.Locator(".shell-sidebar a[aria-current='page']")).ToHaveCSSAsync("color", PrimaryTextStrong); // Inicio

        await tab.GotoAsync("/devices"); // «Revócalo desde Familia», a link in the text
        await Expect(tab.Locator(".info-banner").GetByRole(AriaRole.Link, new() { Name = "Familia" })).ToHaveCSSAsync("color", PrimaryText);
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
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nueva categoría", Exact = true }).ClickAsync();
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
}
