using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The outbox in a real browser (D6, #110): outbox.js keeps the queue in IndexedDB for every tab, and the page's
/// online event (connection.js) sends it. The rules (what is kept, what each answer means) are the Ui tests'; these show the script
/// does its part: kept with no connection, one queue shared by the tabs, sent soon after the browser is online again
/// (sooner than the sender's first wait, 30 seconds). The browser's offline switch (Playwright's) doesn't always fire
/// the online event when it's turned off again (on a busy machine it often doesn't), so the test plays the browser's
/// part, as FocusTests does: it turns the network back on, then fires the event. Everything after that (outbox.js, the
/// sender) is the app's own.
/// </summary>
public sealed class OutboxTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string Unsent = "Sin enviar";

    // A page of the site that doesn't start the app, for the tests of outbox.js alone (the app uses the outbox too: an
    // unpaired one clears it when it starts).
    private const string Bare = "/favicon-48.png";

    [BrowserFact]
    public async Task A_movement_saved_offline_is_kept_shown_unsent_and_sent_once_the_browser_is_online_again()
    {
        var tab = await MovementsAsync();

        await Context.SetOfflineAsync(true);
        var kept = System.Diagnostics.Stopwatch.StartNew(); // the sender's first wait (30 s) starts about now
        await AddAsync(tab, "12000");
        await Expect(Row(tab, "12.000")).ToContainTextAsync(Unsent);
        await OnlineAsync(tab);

        // Sent, and the month reloaded with it, before that wait was up: so the online event did it.
        var left = TimeSpan.FromSeconds(25) - kept.Elapsed;
        Assert.True(left > TimeSpan.FromSeconds(5), "Too slow to tell the online event from the sender's wait.");
        await Expect(tab.GetByText(Unsent)).ToHaveCountAsync(0, new() { Timeout = (float)left.TotalMilliseconds });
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

    [BrowserFact]
    public async Task Two_tabs_changing_the_queue_at_once_take_turns_so_neither_change_is_lost()
    {
        var first = await Context.NewPageAsync();
        var second = await Context.NewPageAsync();
        await first.GotoAsync(Bare);
        await second.GotoAsync(Bare);

        const string load = "async () => { window.outbox = await import('/_content/BudgetManager.Ui/outbox.js'); }";
        await first.EvaluateAsync(load);
        await second.EvaluateAsync(load);

        // Each change takes a second to answer (as .NET could), so without the shared lock both would read the same
        // text, and the second write would drop the first one's change.
        const string change = """
            tag => window.outbox.change({ invokeMethodAsync: (_, latest) => new Promise(r => setTimeout(() => r((latest ?? '') + tag), 1000)) })
            """;
        await Task.WhenAll(first.EvaluateAsync(change, "a"), second.EvaluateAsync(change, "b"));

        Assert.Contains(await QueueTextAsync(first), (string[])["ab", "ba"]); // in either order, both kept
    }

    [BrowserFact]
    public async Task A_change_that_cant_start_because_another_tab_is_stuck_fails_instead_of_waiting_forever()
    {
        var stuck = await Context.NewPageAsync();
        var other = await Context.NewPageAsync();
        await stuck.GotoAsync(Bare);
        await other.GotoAsync(Bare);
        await stuck.EvaluateAsync("() => { navigator.locks.request('budget-outbox', () => new Promise(() => { })); }"); // never let go

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var outcome = await other.EvaluateAsync<string>("""
            async () => {
                const outbox = await import('/_content/BudgetManager.Ui/outbox.js');
                const given = new Promise(r => setTimeout(() => r('waited 30 s'), 30_000));
                const changing = outbox.change({ invokeMethodAsync: () => Promise.resolve(null) }).then(() => 'changed', () => 'failed');
                return Promise.race([changing, given]);
            }
            """);

        Assert.Equal("failed", outcome); // as a store that can't keep: the form still sends
        Assert.InRange(waited.Elapsed, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(20));
    }

    [BrowserFact]
    public async Task A_change_whose_database_doesnt_open_fails_instead_of_waiting_forever()
    {
        var holder = await Context.NewPageAsync();
        var upgrader = await Context.NewPageAsync();
        var other = await Context.NewPageAsync();
        await holder.GotoAsync(Bare);
        await upgrader.GotoAsync(Bare);
        await other.GotoAsync(Bare);

        // The outbox's database, made by outbox.js, then held open by a page that won't let go; another page asks for a
        // newer version of it, which waits on that one, and every later open waits behind it.
        await holder.EvaluateAsync("""
            async () => {
                const outbox = await import('/_content/BudgetManager.Ui/outbox.js');
                await outbox.change({ invokeMethodAsync: () => Promise.resolve(null) });
                window.held = await new Promise(r => { const o = indexedDB.open('budget-outbox', 1); o.onsuccess = () => r(o.result); });
            }
            """);
        await upgrader.EvaluateAsync("() => { indexedDB.open('budget-outbox', 2); }");

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var outcome = await other.EvaluateAsync<string>("""
            async () => {
                const outbox = await import('/_content/BudgetManager.Ui/outbox.js');
                const given = new Promise(r => setTimeout(() => r('waited 30 s'), 30_000));
                const changing = outbox.change({ invokeMethodAsync: () => Promise.resolve(null) }).then(() => 'changed', () => 'failed');
                return Promise.race([changing, given]);
            }
            """);

        Assert.Equal("failed", outcome);
        Assert.InRange(waited.Elapsed, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(20));
    }

    [BrowserFact]
    public async Task A_browser_that_wont_keep_the_storage_still_keeps_the_change()
    {
        var tab = await Context.NewPageAsync();
        await tab.GotoAsync(Bare);

        var outcome = await tab.EvaluateAsync<string>("""
            async () => {
                let unhandled = 0;
                addEventListener('unhandledrejection', () => unhandled++);
                navigator.storage.persist = () => Promise.reject(new Error('Not allowed'));
                const outbox = await import('/_content/BudgetManager.Ui/outbox.js');
                const written = await outbox.change({ invokeMethodAsync: () => Promise.resolve('queue') });
                await new Promise(r => setTimeout(r, 200));
                return `${written}, unhandled: ${unhandled}`;
            }
            """);

        Assert.Equal("queue, unhandled: 0", outcome);
    }

    [BrowserFact]
    public async Task The_device_memory_remembers_across_tabs_and_forgets_when_told()
    {
        var first = await Context.NewPageAsync();
        var second = await Context.NewPageAsync();
        await first.GotoAsync(Bare);
        await second.GotoAsync(Bare);
        const string memory = "async () => window.memory = await import('/_content/BudgetManager.Ui/memory.js')";
        await first.EvaluateAsync(memory);
        await second.EvaluateAsync(memory);

        await first.EvaluateAsync("() => window.memory.remember('member', '{\"name\":\"Ana\"}')");
        var recalled = await second.EvaluateAsync<string?>("() => window.memory.recall('member')");
        var unprefixed = await second.EvaluateAsync<string?>("() => localStorage.getItem('member')");
        await second.EvaluateAsync("() => window.memory.remember('member', null)");

        Assert.Equal("{\"name\":\"Ana\"}", recalled);
        Assert.Null(unprefixed); // kept under the app's own prefix, apart from anything else on the site
        Assert.Null(await first.EvaluateAsync<string?>("() => window.memory.recall('member')"));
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

    // The device's queue as outbox.js keeps it (null: none written). It never makes the database: outbox.js does.
    private static Task<string?> QueueTextAsync(IPage tab) => tab.EvaluateAsync<string?>("""
        () => new Promise((resolve, reject) => {
            const open = indexedDB.open('budget-outbox');
            open.onupgradeneeded = () => open.transaction.abort(); // none yet: leave it to outbox.js
            open.onerror = () => resolve(null);
            open.onsuccess = () => {
                const get = open.result.transaction('outbox').objectStore('outbox').get('queue');
                get.onerror = () => { open.result.close(); reject(get.error); };
                get.onsuccess = () => { open.result.close(); resolve(get.result ?? null); };
            };
        })
        """);
}
