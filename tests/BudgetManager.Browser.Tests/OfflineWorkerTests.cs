using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The published offline worker (#58) serves only the files it was published with: a script on the page can write to
/// its cache, so each cached file is checked against the manifest's hash before it is served.
/// </summary>
public sealed class OfflineWorkerTests(BrowserFixture browser) : IAsyncLifetime
{
    private WorkerSite? _site;
    private IBrowserContext? _context;

    private WorkerSite Site => _site ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);

    private IBrowserContext Context => _context ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);

    public async ValueTask InitializeAsync()
    {
        _site = await WorkerSite.StartAsync();
        _context = await browser.NewContextAsync(_site.Address);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_context is not null)
            {
                await _context.DisposeAsync();
            }
        }
        finally
        {
            if (_site is not null)
            {
                await _site.DisposeAsync();
            }
        }
    }

    [BrowserFact]
    public async Task A_file_altered_in_the_cache_is_fetched_again_and_kept_as_published()
    {
        var tab = await ControlledTabAsync();

        await PutInCacheAsync(tab, "/app.js", "alert('cambiado');");

        Assert.Equal(WorkerSite.Script, await ReadAsync(tab, "/app.js"));
        Assert.Equal(WorkerSite.Script, await tab.EvaluateAsync<string>("path => caches.keys().then(k => caches.open(k[0])).then(c => c.match(path)).then(r => r.text())", "/app.js"));
    }

    [BrowserFact]
    public async Task An_altered_page_is_not_served_and_the_published_one_keeps_its_security_headers()
    {
        var tab = await ControlledTabAsync();

        await PutInCacheAsync(tab, "/index.html", "<!DOCTYPE html><title>Cambiada</title><h1>Cambiada</h1>");
        var response = await tab.ReloadAsync();

        await Expect(tab).ToHaveTitleAsync("Publicada");
        Assert.StartsWith("default-src 'self'", (await response!.AllHeadersAsync())["content-security-policy"], StringComparison.Ordinal);
    }

    [BrowserFact]
    public async Task Offline_the_published_files_are_served_and_an_altered_one_is_not()
    {
        var tab = await ControlledTabAsync();
        await Site.StopAsync();

        Assert.Equal(WorkerSite.Script, await ReadAsync(tab, "/app.js")); // offline use still works

        await PutInCacheAsync(tab, "/app.js", "alert('cambiado');");
        Assert.Equal("failed", await ReadAsync(tab, "/app.js")); // it can't be checked again, so it isn't served
    }

    [BrowserFact]
    public async Task A_file_fetched_again_must_be_the_published_one_too()
    {
        var tab = await ControlledTabAsync();
        await Site.ServeAsync("app.js", "alert('otro');"); // the site no longer serves the published file

        await PutInCacheAsync(tab, "/app.js", "alert('cambiado');");

        Assert.Equal("failed", await ReadAsync(tab, "/app.js"));
    }

    [BrowserFact]
    public async Task A_file_that_was_not_published_is_not_served_from_the_cache()
    {
        var tab = await ControlledTabAsync();

        await PutInCacheAsync(tab, "/extra.js", "alert('puesto');");
        await Site.ServeAsync("other.js", "export const other = 1;");

        Assert.Equal("404", await ReadAsync(tab, "/extra.js")); // the site's answer, not what was put in the cache
        Assert.Equal("export const other = 1;", await ReadAsync(tab, "/other.js"));
        Assert.False(await tab.EvaluateAsync<bool>("path => caches.keys().then(k => caches.open(k[0])).then(c => c.match(path)).then(r => r !== undefined)", "/other.js")); // and it isn't kept
    }

    /// <summary>A tab the worker serves: opened, the worker installed (it caches the files), and reloaded under it.</summary>
    private async Task<IPage> ControlledTabAsync()
    {
        var tab = await Context.NewPageAsync();
        await tab.GotoAsync("/");
        await tab.EvaluateAsync("navigator.serviceWorker.ready.then(() => true)");
        await tab.ReloadAsync();
        await tab.WaitForFunctionAsync("navigator.serviceWorker.controller !== null");
        return tab;
    }

    /// <summary>What a script on the page could do: replace or add a file in the worker's cache.</summary>
    private static async Task PutInCacheAsync(IPage tab, string path, string body) =>
        await tab.EvaluateAsync(
            """
            async ([path, body]) => {
                const name = (await caches.keys()).find(key => key.startsWith('offline-cache-'));
                const type = path.endsWith('.html') ? 'text/html' : 'text/javascript';
                await (await caches.open(name)).put(path, new Response(body, { headers: { 'Content-Type': type } }));
            }
            """,
            new[] { path, body });

    /// <summary>The file's text as the page gets it, its status if it isn't there, or "failed" if the request fails.</summary>
    private static Task<string> ReadAsync(IPage tab, string path) =>
        tab.EvaluateAsync<string>(
            "path => fetch(path).then(r => r.ok ? r.text() : String(r.status), () => 'failed')",
            path);
}
