using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The web app's sign-in in a real browser (#57, D15): what auth.js does across a browser's tabs, which bUnit fakes.
/// Each test runs the real app on its own database; Ana is the first admin (made up, D12).
/// </summary>
public sealed class SignInTests(PostgresFixture postgres, BrowserFixture browser) : IAsyncLifetime
{
    private LiveApp _app = null!;
    private IBrowserContext _context = null!;

    public async ValueTask InitializeAsync()
    {
        _app = await LiveApp.StartAsync(postgres);
        _context = await Browsers.NewContextAsync(browser, _app);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Pairing_lands_signed_in_and_a_reload_stays_signed_in()
    {
        var tab = await Browsers.PairAsync(_context, _app, "Ana");

        await tab.ReloadAsync();

        await Expect(Browsers.Greeting(tab, "Ana")).ToBeVisibleAsync();
        Assert.Equal((1, 0), await DevicesAsync());
    }

    [Fact]
    public async Task A_second_tab_is_signed_in_too_without_revoking_the_device()
    {
        var first = await Browsers.PairAsync(_context, _app, "Ana");

        var second = await Browsers.OpenAsync(_context);
        await Expect(Browsers.Greeting(second, "Ana")).ToBeVisibleAsync();

        await Expect(Browsers.Greeting(first, "Ana")).ToBeVisibleAsync();
        Assert.Equal((1, 0), await DevicesAsync());
    }

    [Fact]
    public async Task Tabs_signing_in_at_once_take_turns_and_keep_the_device()
    {
        var first = await Browsers.PairAsync(_context, _app, "Ana");
        var second = await Browsers.OpenAsync(_context);
        await Expect(Browsers.Greeting(second, "Ana")).ToBeVisibleAsync();

        // Each sign-in takes a second to answer, so two at once would overlap; the lock makes them take turns.
        var (inFlight, most) = (0, 0);
        _context.Request += (_, request) =>
        {
            if (request.Url.EndsWith("/api/auth/token", StringComparison.Ordinal))
            {
                most = Math.Max(most, Interlocked.Increment(ref inFlight));
            }
        };
        _context.RequestFinished += (_, request) => Done(request);
        _context.RequestFailed += (_, request) => Done(request);
        await _context.RouteAsync("**/api/auth/token", async route =>
        {
            await Task.Delay(1_000);
            await route.ContinueAsync();
        });

        await Task.WhenAll(first.ReloadAsync(), second.ReloadAsync());

        await Expect(Browsers.Greeting(first, "Ana")).ToBeVisibleAsync();
        await Expect(Browsers.Greeting(second, "Ana")).ToBeVisibleAsync();
        Assert.Equal(1, most);
        Assert.Equal((1, 0), await DevicesAsync());

        void Done(IRequest request)
        {
            if (request.Url.EndsWith("/api/auth/token", StringComparison.Ordinal))
            {
                Interlocked.Decrement(ref inFlight);
            }
        }
    }

    [Fact]
    public async Task Signing_out_in_one_tab_signs_out_every_tab_and_revokes_the_device()
    {
        var first = await Browsers.PairAsync(_context, _app, "Ana");
        var second = await Browsers.OpenAsync(_context);
        await Expect(Browsers.Greeting(second, "Ana")).ToBeVisibleAsync();

        await first.GetByRole(AriaRole.Button, new() { Name = "Cuenta" }).ClickAsync();
        await first.GetByText("Cerrar sesión").ClickAsync();
        await first.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Cerrar sesión" }).ClickAsync();

        await Expect(Browsers.PairingHeading(first)).ToBeVisibleAsync();
        await Expect(Browsers.PairingHeading(second)).ToBeVisibleAsync();
        await using var db = _app.Db();
        Assert.Equal(RevocationReason.SignedOut, (await db.Devices.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).RevokedReason);
    }

    [Fact]
    public async Task A_device_revoked_elsewhere_shows_pairing_in_every_tab_at_its_next_request()
    {
        var first = await Browsers.PairAsync(_context, _app, "Ana");
        var second = await Browsers.OpenAsync(_context);
        await Expect(Browsers.Greeting(second, "Ana")).ToBeVisibleAsync();

        await _app.RevokeOnlyDeviceAsync(); // an admin revokes it from another device
        await first.GetByRole(AriaRole.Button, new() { Name = "Actualizar" }).ClickAsync();

        await Expect(Browsers.PairingHeading(first)).ToBeVisibleAsync();
        await Expect(Browsers.PairingHeading(second)).ToBeVisibleAsync();
    }

    /// <summary>How many devices there are, and how many of them are revoked.</summary>
    private async Task<(int Devices, int Revoked)> DevicesAsync()
    {
        await using var db = _app.Db();
        var devices = await db.Devices.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        return (devices.Count, devices.Count(d => d.RevokedAt is not null));
    }
}
