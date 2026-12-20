using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A browser test (D31): each one runs the real app on its own database (<see cref="App"/>) and opens it in a fresh
/// browser profile (<see cref="Context"/>), both closed after it. Ana is the first admin (made up, D12). Mark each
/// test <see cref="BrowserFactAttribute"/>.
/// </summary>
public abstract class BrowserTest(BrowserDatabase database, BrowserFixture browser) : IAsyncLifetime
{
    private readonly List<string> _browserLog = [];
    private LiveApp? _app;
    private IBrowserContext? _context;

    protected LiveApp App => _app ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);

    protected IBrowserContext Context => _context ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await LiveApp.StartAsync(database);
        _context = await browser.NewContextAsync(_app);

        // What the browser reports goes to the test's output, which a failed test shows: errors in the page's
        // console or uncaught, and requests that failed or were answered with an error.
        _context.Console += (_, message) => Log(message.Type is "error" or "warning" ? $"console {message.Type}: {message.Text}" : null);
        _context.WebError += (_, error) => Log($"uncaught: {error.Error}");
        _context.RequestFailed += (_, request) => Log($"request failed: {request.Method} {request.Url} ({request.Failure})");
        _context.Response += (_, response) => Log(response.Status >= 400 ? $"response {response.Status}: {response.Request.Method} {response.Url}" : null);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_browserLog)
        {
            foreach (var line in _browserLog)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(line);
            }
        }

        try
        {
            if (_context is not null)
            {
                await _context.DisposeAsync();
            }
        }
        finally
        {
            if (_app is not null)
            {
                await _app.DisposeAsync();
            }

            GC.SuppressFinalize(this);
        }
    }

    private void Log(string? line)
    {
        if (line is not null)
        {
            lock (_browserLog)
            {
                _browserLog.Add($"{DateTime.UtcNow:HH:mm:ss.fff} {line}");
            }
        }
    }

    /// <summary>Makes Ana the first admin and pairs this browser as her, in a new tab.</summary>
    protected async Task<IPage> PairAnaAsync() => await Screens.PairAsync(Context, await App.BootstrapAdminAsync("Ana"), "Ana");
}
