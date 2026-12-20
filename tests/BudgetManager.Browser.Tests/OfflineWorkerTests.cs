using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The published offline worker (#58) serves only the files it was published with, as published: a script on the page
/// can write to its cache, so each cached file's contents are checked against the manifest's hash before it is served,
/// and nothing else stored with them is used.
/// </summary>
public sealed class OfflineWorkerTests(BrowserFixture browser) : IAsyncLifetime
{
    private WorkerSite? _site;
    private LoggedContext? _context;

    private WorkerSite Site => _site ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);

    private IBrowserContext Context => (_context ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted)).Context;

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
        Assert.Equal(WorkerSite.Script, await CachedAsync(tab, "/app.js"));
    }

    [BrowserFact]
    public async Task An_altered_page_is_not_served_the_published_one_is_kept_and_keeps_its_security_headers()
    {
        var tab = await ControlledTabAsync();

        await PutInCacheAsync(tab, "/index.html", "<!DOCTYPE html><title>Cambiada</title><h1>Cambiada</h1>");
        var response = await tab.ReloadAsync();

        await Expect(tab).ToHaveTitleAsync("Publicada");
        Assert.StartsWith("default-src 'self'", (await response!.AllHeadersAsync())["content-security-policy"], StringComparison.Ordinal);
        Assert.Equal(WorkerSite.Page, await CachedAsync(tab, "/index.html"));
    }

    [BrowserFact]
    public async Task A_published_page_stored_with_a_redirect_is_served_without_it()
    {
        var tab = await ControlledTabAsync();

        // The published page, with a redirect elsewhere stored beside it.
        await PutInCacheAsync(tab, "/index.html", WorkerSite.Page, status: 302, extraHeader: ["Location", "https://example.invalid/"]);
        var response = await tab.ReloadAsync();

        await Expect(tab).ToHaveTitleAsync("Publicada");
        Assert.StartsWith(Site.Address, tab.Url, StringComparison.Ordinal);
        var headers = await response!.AllHeadersAsync(); // built by the worker: its own headers, the API's and the proxy's
        Assert.Equal(("200", "no-referrer", "nosniff"), (response.Status.ToString(System.Globalization.CultureInfo.InvariantCulture), headers["referrer-policy"], headers["x-content-type-options"]));
        Assert.StartsWith("default-src 'self'", headers["content-security-policy"], StringComparison.Ordinal);
    }

    [BrowserFact]
    public async Task A_published_script_stored_as_another_type_is_served_as_a_script()
    {
        var tab = await ControlledTabAsync();

        await PutInCacheAsync(tab, "/app.js", WorkerSite.Script, contentType: "text/plain");

        Assert.Equal("publicado", await tab.EvaluateAsync<string>("import('/app.js').then(module => module.origin, () => 'failed')"));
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
    public async Task A_file_that_was_not_published_is_neither_served_from_the_cache_nor_kept()
    {
        var tab = await ControlledTabAsync();

        await PutInCacheAsync(tab, "/extra.js", "alert('puesto');");
        await Site.ServeAsync("other.js", "export const other = 1;");

        Assert.Equal("404", await ReadAsync(tab, "/extra.js")); // the site's answer, not what was put in the cache
        Assert.Equal("export const other = 1;", await ReadAsync(tab, "/other.js"));
        Assert.Null(await CachedAsync(tab, "/other.js"));
    }

    [BrowserFact]
    public async Task Each_kind_of_kept_file_is_served_with_its_own_type_and_the_proxy_s_headers()
    {
        var tab = await ControlledTabAsync();

        foreach (var (path, type) in WorkerSite.Kept)
        {
            var headers = await tab.EvaluateAsync<Dictionary<string, string>>(
                "path => fetch(path).then(r => Object.fromEntries(r.headers.entries()))", path);
            Assert.Equal((path, type, "nosniff", "no-referrer"), (path, headers["content-type"], headers["x-content-type-options"], headers["referrer-policy"]));
        }

        // A module compiles as it downloads only with exactly application/wasm.
        Assert.True(await tab.EvaluateAsync<bool>("WebAssembly.compileStreaming(fetch('/module.wasm')).then(() => true)"));
    }

    [BrowserFact]
    public async Task Other_languages_globalization_data_comes_from_the_site_and_is_not_kept()
    {
        var tab = await ControlledTabAsync();

        Assert.Equal(WorkerSite.Kept.Count, (await CachedPathsAsync(tab)).Count(WorkerSite.Kept.ContainsKey)); // the kept ones are
        Assert.Equal("200", await StatusAsync(tab, WorkerSite.NotKept));
        Assert.DoesNotContain(WorkerSite.NotKept, await CachedPathsAsync(tab));
    }

    [BrowserFact]
    public async Task Opening_a_published_file_itself_shows_that_file_not_the_page()
    {
        var tab = await ControlledTabAsync();

        await tab.GotoAsync("/app.js");

        await Expect(tab.Locator("body")).ToContainTextAsync("publicado");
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

    /// <summary>What a script on the page could do: replace or add a file in the worker's cache, with any status and headers.</summary>
    private static async Task PutInCacheAsync(
        IPage tab, string path, string body, int status = 200, string? contentType = null, string[]? extraHeader = null) =>
        await tab.EvaluateAsync(
            """
            async ([path, body, status, type, extra]) => {
                const headers = { 'Content-Type': type ?? (path.endsWith('.html') ? 'text/html' : 'text/javascript') };
                if (extra) {
                    headers[extra[0]] = extra[1];
                }

                const name = (await caches.keys()).find(key => key.startsWith('offline-cache-'));
                await (await caches.open(name)).put(path, new Response(body, { status, headers }));
            }
            """,
            new object?[] { path, body, status, contentType, extraHeader });

    /// <summary>The text the worker's cache holds for <paramref name="path"/>, or null.</summary>
    private static Task<string?> CachedAsync(IPage tab, string path) =>
        tab.EvaluateAsync<string?>(
            """
            async path => {
                const name = (await caches.keys()).find(key => key.startsWith('offline-cache-'));
                const response = await (await caches.open(name)).match(path);
                return response ? await response.text() : null;
            }
            """,
            path);

    /// <summary>The paths of everything in the worker's cache.</summary>
    private static async Task<IReadOnlyList<string>> CachedPathsAsync(IPage tab) =>
        await tab.EvaluateAsync<string[]>(
            """
            async () => {
                const name = (await caches.keys()).find(key => key.startsWith('offline-cache-'));
                return (await (await caches.open(name)).keys()).map(request => new URL(request.url).pathname);
            }
            """);

    private static Task<string> StatusAsync(IPage tab, string path) =>
        tab.EvaluateAsync<string>("path => fetch(path).then(r => String(r.status), () => 'failed')", path);

    /// <summary>The file's text as the page gets it, its status if it isn't there, or "failed" if the request fails.</summary>
    private static Task<string> ReadAsync(IPage tab, string path) =>
        tab.EvaluateAsync<string>(
            "path => fetch(path).then(r => r.ok ? r.text() : String(r.status), () => 'failed')",
            path);
}
