using BudgetManager.Infrastructure.Categories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A browser test of the app (D31): each one runs the real app on its own database (<see cref="App"/>) and opens it in
/// a fresh browser profile (<see cref="Context"/>, <see cref="LoggedContext"/>), both closed after it. Ana is the first
/// admin (made up, D12). Mark each test <see cref="BrowserFactAttribute"/>.
/// </summary>
public abstract class BrowserTest(BrowserDatabase database, BrowserFixture browser) : IAsyncLifetime
{
    private LiveApp? _app;
    private LoggedContext? _context;

    protected LiveApp App => _app ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted);

    protected IBrowserContext Context => (_context ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted)).Context;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A page of the site that doesn't start the app, for tests of a script alone (the app would use it too: an unpaired
    /// one clears the outbox when it starts, say).
    /// </summary>
    protected const string Bare = "/favicon-48.png";

    public async ValueTask InitializeAsync()
    {
        _app = await LiveApp.StartAsync(database);
        _context = await browser.NewContextAsync(_app.Address);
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
            if (_app is not null)
            {
                await _app.DisposeAsync();
            }

            GC.SuppressFinalize(this);
        }
    }

    /// <summary>A button left with its icon alone (its text hidden on a phone) has it in the middle (#203).</summary>
    protected static async Task AssertIconCenteredAsync(ILocator button)
    {
        var box = (await button.BoundingBoxAsync())!;
        var icon = (await button.Locator("svg").BoundingBoxAsync())!;
        Assert.Equal(box.X + (box.Width / 2), icon.X + (icon.Width / 2), 0.6);
    }

    /// <summary>Whether it shows within a few seconds (for what the app does once it is listening, tried again until then).</summary>
    protected static async Task<bool> ShowsWithinAsync(ILocator locator)
    {
        try
        {
            await Expect(locator).ToBeVisibleAsync(new() { Timeout = 3_000 });
            return true;
        }
        catch (PlaywrightException)
        {
            return false;
        }
    }

    /// <summary>
    /// An amount field once money.js watches it (#157): MoneyField loads the script after its first render, and until
    /// then the field works with the caret left at the end (its documented fallback), so a test typing mid-number, or
    /// tapping «−», must not start sooner. Its <c>track</c> gives the field a <c>value</c> property of its own.
    /// </summary>
    protected static async Task<ILocator> WatchedAsync(ILocator input)
    {
        await input.Page.WaitForFunctionAsync("i => Object.hasOwn(i, 'value')", await input.ElementHandleAsync());
        return input;
    }

    // The tidy text is drawn first (the browser puts the caret at its end), then money.js puts the caret back: wait for
    // the caret, as for the text.
    protected static Task CaretAtAsync(ILocator input, int at) => Expect(input).ToHaveJSPropertyAsync("selectionStart", at);

    /// <summary>The web app's new-version bar, shown as its page shows it when a new version waits (#update-bar).</summary>
    protected static async Task<ILocator> ShowUpdateBarAsync(IPage tab)
    {
        var bar = tab.Locator("#update-bar");
        await bar.EvaluateAsync("bar => bar.hidden = false");
        await Expect(bar).ToBeVisibleAsync();
        return bar;
    }

    /// <summary>A text's letter spacing, as a share of its size (a pairing code's is .15em, budget.css).</summary>
    protected static async Task<double> SpacingAsync(ILocator text) =>
        await text.EvaluateAsync<double>("e => parseFloat(getComputedStyle(e).letterSpacing) / parseFloat(getComputedStyle(e).fontSize)");

    /// <summary>Makes Ana the first admin and pairs this browser as her, in a new tab.</summary>
    protected async Task<IPage> PairAnaAsync() => await Screens.PairAsync(Context, await App.BootstrapAdminAsync("Ana"), "Ana");

    /// <summary>A category with a concept and a rubro (made up): Categorías shows a panel, and a movement can be logged.</summary>
    protected async Task AddRubroAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var tree = scope.ServiceProvider.GetRequiredService<CategoryTree>();
        var category = await tree.AddCategoryAsync(new("Viajes", 0m), Ct);
        var concept = await tree.AddConceptAsync(category.Id, "Transporte", Ct);
        await tree.AddRubroAsync(concept.Id, "Bus", Ct);
    }
}
