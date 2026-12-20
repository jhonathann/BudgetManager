using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>What the browser tests do with the app's screens (their Spanish texts, D28).</summary>
internal static class Browsers
{
    static Browsers()
    {
        // The first load downloads the web app (.NET in WebAssembly): give it time on a slow CI machine.
        SetDefaultExpectTimeout(30_000);
    }

    /// <summary>A fresh browser profile for the app: its tabs share cookies, locks and broadcasts, like a phone's browser.</summary>
    public static Task<IBrowserContext> NewContextAsync(BrowserFixture browser, LiveApp app) =>
        browser.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.Address,
            IgnoreHTTPSErrors = true, // the test's own certificate
            Locale = "es-CO",
            TimezoneId = "America/Bogota",
        });

    /// <summary>Opens the app in a new tab.</summary>
    public static async Task<IPage> OpenAsync(IBrowserContext context, string path = "/")
    {
        var tab = await context.NewPageAsync();
        await tab.GotoAsync(path);
        return tab;
    }

    /// <summary>Creates <paramref name="name"/> as the first admin and pairs this browser as them, in a new tab.</summary>
    public static async Task<IPage> PairAsync(IBrowserContext context, LiveApp app, string name)
    {
        var code = await app.BootstrapAdminAsync(name);
        var tab = await OpenAsync(context);
        await Expect(PairingHeading(tab)).ToBeVisibleAsync();
        await tab.GetByLabel("Código").FillAsync(code);
        await tab.GetByLabel("Nombre de este dispositivo").FillAsync("Navegador de prueba");
        await tab.GetByRole(AriaRole.Button, new() { Name = "Vincular" }).ClickAsync();
        await Expect(Greeting(tab, name)).ToBeVisibleAsync();
        return tab;
    }

    /// <summary>Inicio's greeting: the tab is signed in as <paramref name="name"/>.</summary>
    public static ILocator Greeting(IPage tab, string name) =>
        tab.GetByRole(AriaRole.Heading, new() { Name = $"Hola, {name}" });

    /// <summary>The pairing screen's heading: the tab is signed out.</summary>
    public static ILocator PairingHeading(IPage tab) =>
        tab.GetByRole(AriaRole.Heading, new() { Name = "Vincular este dispositivo" });
}
