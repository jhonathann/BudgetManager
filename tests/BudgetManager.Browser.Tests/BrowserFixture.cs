using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// One headless Chromium for every test (D31), started only in the browser tests' own run (<see cref="BrowserFactAttribute"/>).
/// Each test opens its own context: a fresh browser profile, so its tabs share a cookie jar, Web Locks and
/// BroadcastChannel as a family member's browser does, and nothing else.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async ValueTask InitializeAsync()
    {
        if (!BrowserFactAttribute.Enabled)
        {
            return; // a run of the other tests: the browser tests are skipped, so no browser starts
        }

        // The first load downloads the web app (.NET in WebAssembly): every wait allows for a slow machine.
        Assertions.SetDefaultExpectTimeout(30_000);
        _playwright = await Playwright.CreateAsync();
        try
        {
            _browser = await _playwright.Chromium.LaunchAsync();
        }
        catch (PlaywrightException exception) when (exception.Message.Contains("Executable doesn't exist", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Chromium for the browser tests isn't installed: see docs/development.md, \"Browser tests\".", exception);
        }
    }

    /// <summary>A fresh browser profile for <paramref name="app"/>: its tabs share cookies, locks and broadcasts, like a phone's browser.</summary>
    public Task<IBrowserContext> NewContextAsync(LiveApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return NewContextAsync(app.Address);
    }

    /// <summary>A fresh browser profile for the site at <paramref name="address"/>.</summary>
    public Task<IBrowserContext> NewContextAsync(string address)
    {
        var browser = _browser ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);
        return browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = address,
            IgnoreHTTPSErrors = true, // the test's own certificate
            Locale = "es-CO",
            TimezoneId = "America/Bogota",
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
    }
}
