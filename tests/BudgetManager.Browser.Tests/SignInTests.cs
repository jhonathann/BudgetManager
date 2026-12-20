using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The web app's sign-in in a real browser (#57, D15): what auth.js does across a browser's tabs, which bUnit fakes,
/// and the device cookie it relies on. Each test runs the real app on its own database; Ana is the first admin
/// (made up, D12).
/// </summary>
public sealed class SignInTests(PostgresFixture postgres, BrowserFixture browser) : IAsyncLifetime
{
    private const string CookieName = "__Host-budget-device";

    private LiveApp? _app;
    private IBrowserContext? _context;

    private LiveApp App => _app!;

    private IBrowserContext Context => _context!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await LiveApp.StartAsync(postgres);
        _context = await browser.NewContextAsync(_app);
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
        }
    }

    [BrowserFact]
    public async Task Pairing_lands_signed_in_with_the_device_cookie_and_a_reload_stays_signed_in()
    {
        var tab = await PairAnaAsync();

        // The device token lives in a cookie no script can read, sent only to this site, over HTTPS (D15).
        var cookie = Assert.Single(await Context.CookiesAsync());
        Assert.Equal((CookieName, true, true, SameSiteAttribute.Strict, "/"), (cookie.Name, cookie.HttpOnly, cookie.Secure, cookie.SameSite, cookie.Path));
        await tab.ReloadAsync();

        await Expect(Screens.Greeting(tab, "Ana")).ToBeVisibleAsync();
        Assert.Equal((1, 0), await DevicesAsync());
    }

    [BrowserFact]
    public async Task A_second_tab_is_signed_in_too_without_revoking_the_device()
    {
        var first = await PairAnaAsync();

        var second = await Screens.OpenAsync(Context);

        await Expect(Screens.Greeting(second, "Ana")).ToBeVisibleAsync();
        await Expect(Screens.Greeting(first, "Ana")).ToBeVisibleAsync();
        Assert.Equal((1, 0), await DevicesAsync());
    }

    [BrowserFact]
    public async Task Tabs_signing_in_at_once_take_turns_and_keep_the_device()
    {
        var first = await PairAnaAsync();
        var second = await Screens.OpenAsync(Context);
        await Expect(Screens.Greeting(second, "Ana")).ToBeVisibleAsync();

        // A sign-in is held until a second one asks too (or 5 s pass): without the lock both are in flight together;
        // with it, the second waits its turn, and finds the first one's access token.
        var gate = new object();
        var (arrived, inFlight, most) = (0, 0, 0);
        var secondArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Context.RouteAsync("**/api/auth/token", async route =>
        {
            lock (gate)
            {
                most = Math.Max(most, ++inFlight);
                if (++arrived >= 2)
                {
                    secondArrived.TrySetResult();
                }
            }

            await Task.WhenAny(secondArrived.Task, Task.Delay(5_000, Ct));
            await route.ContinueAsync();
        });
        Context.RequestFinished += (_, request) => Done(request);
        Context.RequestFailed += (_, request) => Done(request);

        await Task.WhenAll(first.ReloadAsync(), second.ReloadAsync());

        await Expect(Screens.Greeting(first, "Ana")).ToBeVisibleAsync();
        await Expect(Screens.Greeting(second, "Ana")).ToBeVisibleAsync();
        Assert.Equal(1, most);
        await using var db = App.Db();
        var device = await db.Devices.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(((DateTimeOffset?)null, (DateTimeOffset?)null), (device.RevokedAt, device.RepeatedSignInAt)); // no two sign-ins with one cookie

        void Done(IRequest request)
        {
            if (request.Url.EndsWith("/api/auth/token", StringComparison.Ordinal))
            {
                lock (gate)
                {
                    inFlight--;
                }
            }
        }
    }

    [BrowserFact]
    public async Task Signing_out_in_one_tab_signs_out_every_tab_revokes_the_device_and_deletes_the_cookie()
    {
        var first = await PairAnaAsync();
        var second = await Screens.OpenAsync(Context);
        await Expect(Screens.Greeting(second, "Ana")).ToBeVisibleAsync();

        await first.GetByRole(AriaRole.Button, new() { Name = "Cuenta" }).ClickAsync();
        await first.GetByText("Cerrar sesión").ClickAsync();
        await first.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Cerrar sesión" }).ClickAsync();

        await Expect(Screens.PairingHeading(first)).ToBeVisibleAsync();
        await Expect(Screens.PairingHeading(second)).ToBeVisibleAsync();
        Assert.Empty(await Context.CookiesAsync());
        await using var db = App.Db();
        Assert.Equal(RevocationReason.SignedOut, (await db.Devices.AsNoTracking().SingleAsync(Ct)).RevokedReason);
    }

    [BrowserFact]
    public async Task A_device_revoked_elsewhere_shows_pairing_in_every_tab_once_one_of_them_asks_the_server()
    {
        var first = await PairAnaAsync();
        var second = await Screens.OpenAsync(Context);
        await Expect(Screens.Greeting(second, "Ana")).ToBeVisibleAsync();

        await RevokeTheDeviceAsync(); // an admin revokes it from another device
        await first.GetByRole(AriaRole.Button, new() { Name = "Actualizar" }).ClickAsync();

        await Expect(Screens.PairingHeading(first)).ToBeVisibleAsync();
        await Expect(Screens.PairingHeading(second)).ToBeVisibleAsync(); // told by the first tab: it asks nothing itself
    }

    /// <summary>Makes Ana the first admin and pairs this browser as her, in a new tab.</summary>
    private async Task<IPage> PairAnaAsync() => await Screens.PairAsync(Context, await App.BootstrapAdminAsync("Ana"), "Ana");

    /// <summary>Revokes the only device, as an admin does from another device (Familia).</summary>
    private async Task RevokeTheDeviceAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        await using var db = App.Db();
        var device = await db.Devices.AsNoTracking().SingleAsync(Ct);
        await scope.ServiceProvider.GetRequiredService<MemberAdministration>().RevokeDeviceAsync(device.Id, device.MemberId, actingDeviceId: null, Ct);
    }

    /// <summary>How many devices there are, and how many of them are revoked.</summary>
    private async Task<(int Devices, int Revoked)> DevicesAsync()
    {
        await using var db = App.Db();
        var devices = await db.Devices.AsNoTracking().ToListAsync(Ct);
        return (devices.Count, devices.Count(d => d.RevokedAt is not null));
    }
}
