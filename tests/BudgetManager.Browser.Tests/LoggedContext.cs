using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A browser profile for one test (<see cref="BrowserFixture.NewContextAsync"/>) whose browser reports go to the test's
/// output, which a failed test shows: errors in a page's console or uncaught, and requests that failed or were
/// answered with an error. Closing it writes them out, then closes the profile.
/// </summary>
public sealed class LoggedContext : IAsyncDisposable
{
    private readonly List<string> _log = [];

    private LoggedContext(IBrowserContext context)
    {
        Context = context;
        context.Console += (_, message) => Log(message.Type is "error" or "warning" ? $"console {message.Type}: {message.Text}" : null);
        context.WebError += (_, error) => Log($"uncaught: {error.Error}");
        context.RequestFailed += (_, request) => Log($"request failed: {request.Method} {request.Url} ({request.Failure})");
        context.Response += (_, response) => Log(response.Status >= 400 ? $"response {response.Status}: {response.Request.Method} {response.Url}" : null);
    }

    public IBrowserContext Context { get; }

    /// <summary>Opens a fresh profile for the site at <paramref name="address"/>.</summary>
    public static async Task<LoggedContext> OpenAsync(BrowserFixture browser, string address)
    {
        ArgumentNullException.ThrowIfNull(browser);
        return new LoggedContext(await browser.NewContextAsync(address));
    }

    public async ValueTask DisposeAsync()
    {
        lock (_log)
        {
            foreach (var line in _log)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(line);
            }
        }

        await Context.DisposeAsync();
    }

    private void Log(string? line)
    {
        if (line is not null)
        {
            lock (_log)
            {
                _log.Add($"{DateTime.UtcNow:HH:mm:ss.fff} {line}");
            }
        }
    }
}
