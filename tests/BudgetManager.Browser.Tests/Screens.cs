using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>What the browser tests do on the app's screens, by their Spanish texts (D28).</summary>
internal static class Screens
{
    /// <summary>Opens the app in a new tab.</summary>
    public static async Task<IPage> OpenAsync(IBrowserContext context)
    {
        var tab = await context.NewPageAsync();
        await tab.GotoAsync("/");
        return tab;
    }

    /// <summary>Pairs this browser with <paramref name="code"/>, in a new tab, and waits for Inicio to greet <paramref name="name"/>.</summary>
    public static async Task<IPage> PairAsync(IBrowserContext context, string code, string name)
    {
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
