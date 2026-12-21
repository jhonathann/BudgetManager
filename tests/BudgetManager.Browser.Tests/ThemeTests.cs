using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The parts of the look that only a browser applies (#91, budget.css): bUnit renders no CSS, and budget.css wins over
/// MudBlazor's own rules by naming its classes, so a MudBlazor update that renames one shows up here.
/// </summary>
public sealed class ThemeTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string FocusRing = "rgb(182, 156, 255)"; // --primary-focus
    private const string PrimaryText = "rgb(196, 176, 255)"; // --primary-text
    private const string PrimaryBorder = "rgb(155, 123, 255)"; // --primary-border

    [BrowserFact]
    public async Task Keyboard_focus_shows_the_ring_on_buttons_and_links_and_links_read_in_the_lighter_purple()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/no-such-screen");
        var home = tab.GetByRole(AriaRole.Link, new() { Name = "Volver al inicio" });
        await Expect(home).ToBeVisibleAsync();
        Assert.Equal(PrimaryText, await home.EvaluateAsync<string>("e => getComputedStyle(e).color"));

        var button = await TabToAsync(tab, "BUTTON", text: null);
        var link = await TabToAsync(tab, "A", "Volver al inicio");

        Assert.Equal(("solid", FocusRing), button);
        Assert.Equal(("solid", FocusRing), link);
    }

    [BrowserFact]
    public async Task A_focused_field_shows_its_border_and_label_in_the_lighter_purples()
    {
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/members");
        var name = tab.GetByLabel("Nuevo miembro");
        await name.FocusAsync();

        // MudBlazor eases the border's colour in: the assertions wait for it.
        var field = name.Locator("xpath=ancestor::div[contains(@class, 'mud-input-control')][1]");
        await Expect(field.Locator(".mud-input-outlined-border")).ToHaveCSSAsync("border-top-color", PrimaryBorder);
        await Expect(field.Locator("label")).ToHaveCSSAsync("color", PrimaryText);
    }

    [BrowserFact]
    public async Task With_reduced_motion_spinners_still_turn_and_a_text_field_s_underline_and_placeholder_read()
    {
        var tab = await PairAnaAsync();
        await tab.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });

        // Elements as MudBlazor renders them, in states a screen shows only for a moment (a spinner while loading) or
        // in a dialog: what is checked is that budget.css's rules reach them.
        var styles = await tab.EvaluateAsync<string[]>(
            """
            () => {
                const host = document.createElement('div');
                host.innerHTML = '<div class="mud-progress-circular mud-progress-indeterminate"></div>' +
                    '<div class="mud-progress-circular"></div>' +
                    '<div class="mud-input mud-input-underline"><input placeholder="x"></div>';
                document.body.append(host);
                const [spinner, still, field] = host.children;
                return [getComputedStyle(spinner).animationIterationCount, getComputedStyle(still).transitionDuration,
                        getComputedStyle(field, '::after').borderBottomColor,
                        getComputedStyle(field.querySelector('input'), '::placeholder').color];
            }
            """);

        Assert.Equal(["infinite", "1e-05s", PrimaryBorder, "rgb(122, 143, 125)"], styles);
    }

    // Presses Tab until the focused element is a <tagName> (with that text, if given), and returns its outline.
    private static async Task<(string Style, string Color)> TabToAsync(IPage tab, string tagName, string? text)
    {
        for (var i = 0; i < 40; i++)
        {
            await tab.Keyboard.PressAsync("Tab");
            var focused = await tab.EvaluateAsync<string[]>(
                """
                () => {
                    const e = document.activeElement, s = getComputedStyle(e);
                    return [e.tagName, e.textContent.trim(), s.outlineStyle, s.outlineColor];
                }
                """);
            if (focused[0] == tagName && (text is null || focused[1] == text))
            {
                return (focused[2], focused[3]);
            }
        }

        throw new InvalidOperationException($"Tab never reached a {tagName} {text}");
    }
}
