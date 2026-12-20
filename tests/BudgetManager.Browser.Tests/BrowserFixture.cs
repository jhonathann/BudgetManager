using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// One headless Chromium for every test (D31). Each test opens its own context: a fresh browser profile, so its tabs
/// share a cookie jar, Web Locks and BroadcastChannel as a family member's browser does, and nothing else.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public IBrowser Browser => _browser ?? throw new InvalidOperationException("The browser hasn't started.");

    public async ValueTask InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();
        try
        {
            _browser = await _playwright.Chromium.LaunchAsync();
        }
        catch (PlaywrightException exception) when (exception.Message.Contains("Executable doesn't exist", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Chromium for the browser tests isn't installed. Build, then run once: " +
                "pwsh tests/BudgetManager.Browser.Tests/bin/Debug/net10.0/playwright.ps1 install --only-shell chromium (docs/development.md, \"Browser tests\").",
                exception);
        }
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
