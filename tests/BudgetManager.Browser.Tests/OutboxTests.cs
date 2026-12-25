using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The outbox in a real browser (D6, #110): outbox.js keeps the queue in IndexedDB for every tab, and the browser's
/// online event sends it. The rules (what is kept, what each answer means) are the Ui tests'; these show the script
/// does its part: kept with no connection, one queue shared by the tabs, sent soon after the browser is online again
/// (sooner than the sender's first wait, 30 seconds). The browser's offline switch (Playwright's) doesn't always fire
/// the online event when it's turned off again (on a busy machine it often doesn't), so the test plays the browser's
/// part, as FocusTests does: it turns the network back on, then fires the event. Everything after that (outbox.js, the
/// sender) is the app's own.
/// </summary>
public sealed class OutboxTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string Unsent = "Sin enviar";

    [BrowserFact]
    public async Task A_movement_saved_offline_is_kept_shown_unsent_and_sent_once_the_browser_is_online_again()
    {
        var tab = await MovementsAsync();

        await Context.SetOfflineAsync(true);
        await AddAsync(tab, "12000");
        await Expect(Row(tab, "12.000")).ToContainTextAsync(Unsent);
        await OnlineAsync(tab);

        // Sent, and the month reloaded with it: sooner than the sender's first wait (30 s), so the online event did it.
        await Expect(tab.GetByText(Unsent)).ToHaveCountAsync(0, new() { Timeout = 15_000 });
        await Expect(Row(tab, "12.000")).ToHaveCountAsync(1);
    }

    [BrowserFact]
    public async Task Tabs_share_one_queue_on_the_device_and_one_left_open_sends_it_all()
    {
        var first = await MovementsAsync();
        var second = await Context.NewPageAsync();
        await second.GotoAsync("/movements");
        await ReadyAsync(second);

        await Context.SetOfflineAsync(true);
        await AddAsync(first, "12000");
        await AddAsync(second, "30000"); // its change starts from the latest queue: the first tab's movement stays
        await first.CloseAsync();
        Assert.Equal(2, await QueuedAsync(second));
        await OnlineAsync(second);

        await Expect(second.GetByText(Unsent)).ToHaveCountAsync(0, new() { Timeout = 15_000 });
        await Expect(Row(second, "12.000")).ToHaveCountAsync(1);
        await Expect(Row(second, "30.000")).ToHaveCountAsync(1);
        Assert.Equal(0, await QueuedAsync(second));
    }

    // Movimientos, with a rubro to log a movement in, ready to log one offline.
    private async Task<IPage> MovementsAsync()
    {
        await AddRubroAsync();
        var tab = await PairAnaAsync();
        await tab.GotoAsync("/movements");
        await ReadyAsync(tab);
        return tab;
    }

    // The form opened once, online, so the script its amount field loads on first use (money.js) is in: the app's
    // service worker keeps it for offline use, and these tests run without one.
    private static async Task ReadyAsync(IPage tab)
    {
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
        var dialog = tab.Locator(".movement-dialog");
        await dialog.Locator(".movement-amount input").FillAsync("1");
        await Expect(dialog.Locator(".movement-amount input")).ToHaveValueAsync("1");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);
    }

    // A new movement in Bus, for this amount, saved.
    private static async Task AddAsync(IPage tab, string amount)
    {
        await tab.GetByRole(AriaRole.Button, new() { Name = "Nuevo movimiento", Exact = true }).ClickAsync();
        var dialog = tab.Locator(".movement-dialog");
        await dialog.Locator(".movement-amount input").FillAsync(amount);
        await dialog.Locator(".movement-rubro input").FillAsync("Bus");
        await tab.Locator(".movement-rubro-options").GetByText("Bus").First.ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Agregar", Exact = true }).ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);
    }

    // The network back on, and the tab told so, as a browser does.
    private async Task OnlineAsync(IPage tab)
    {
        await Context.SetOfflineAsync(false);
        await tab.EvaluateAsync("() => dispatchEvent(new Event('online'))");
    }

    private static ILocator Row(IPage tab, string amount) => tab.Locator(".list-row.movement").Filter(new() { HasText = amount });

    // How many movements the device's queue holds, as outbox.js keeps it.
    private static async Task<int> QueuedAsync(IPage tab) =>
        await QueueTextAsync(tab) is { } text ? System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("movements").GetArrayLength() : 0;

    // The device's queue as outbox.js keeps it (null: none written).
    private static Task<string?> QueueTextAsync(IPage tab) => tab.EvaluateAsync<string?>("""
        () => new Promise((resolve, reject) => {
            const open = indexedDB.open('budget-outbox');
            open.onerror = () => reject(open.error);
            open.onsuccess = () => {
                const get = open.result.transaction('outbox').objectStore('outbox').get('queue');
                get.onerror = () => reject(get.error);
                get.onsuccess = () => { open.result.close(); resolve(get.result ?? null); };
            };
        })
        """);
}
