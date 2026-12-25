using System.Net;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using static BudgetManager.Ui.Tests.Outbox.MovementOutboxTests;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>The outbox and the device's sign-in (D6, D15): sending once signed in, and what a refused device loses.</summary>
public sealed class OutboxLifecycleTests : UiTestContext
{
    private readonly MemoryOutboxStore _store = new();

    public OutboxLifecycleTests()
    {
        Services.AddSingleton<IOutboxStore>(_store);
        Api.Answer("api/me/devices", new List<BudgetManager.Contracts.Auth.DeviceResponse>()); // a simple screen to open
    }

    private MovementOutbox Outbox => Services.GetRequiredService<MovementOutbox>();

    private IRenderedComponent<Routes> Open()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/devices");
        return Render<Routes>();
    }

    // Waits for what isn't drawn (the queue), at most 10 seconds.
    private static async Task Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "It didn't happen.");
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }
    }

    private static MovementResponse Saved(MovementRequest r) =>
        new(r.Id!.Value, r.RubroId!.Value, r.OccurredOn!.Value, r.Amount!.Value, r.Merchant, r.Note, MovementSource.Manual, Member.MemberId, Now, null);

    [Fact]
    public async Task Once_signed_in_the_kept_ones_are_sent_without_holding_up_the_screens()
    {
        var request = Movement();
        await Outbox.QueueAsync(request, Member.MemberId, Now);
        var held = Api.Hold("api/movements", "POST");
        Api.Answer("api/movements", Saved(request), "POST", HttpStatusCode.Created);

        var app = Open();

        app.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll(".shell"))); // the screens, while it is sent
        held.SetResult();
        await Until(() => Outbox.Queue.Count == 0); // nothing on this screen redraws for it: watched directly
    }

    [Fact]
    public async Task Signed_in_after_a_retry_the_kept_ones_are_sent()
    {
        var request = Movement();
        await Outbox.QueueAsync(request, Member.MemberId, Now);
        Api.Answer("api/movements", Saved(request), "POST", HttpStatusCode.Created);
        SignIn.SetResult(new AuthResult(0)); // the server out of reach at startup
        var app = Open();
        app.WaitForAssertion(() => Assert.Equal("Sin conexión", app.Find("h1").TextContent));
        Assert.Empty(Api.To("api/movements", "POST"));
        SignIn.SetResult(SignedIn());

        app.FindAll("button").Single(b => b.TextContent.Contains("Reintentar", StringComparison.Ordinal)).Click();

        await Until(() => Outbox.Queue.Count == 0);
    }

    [Fact]
    public async Task A_device_the_server_refuses_loses_what_it_kept()
    {
        await Outbox.QueueAsync(Movement(), Member.MemberId, Now);
        SignIn.SetResult(new AuthResult(401, "")); // revoked: the server's answer (a browser's 401 always is)

        var app = Open();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        await Until(() => Outbox.Queue.Count == 0);
    }

    [Fact]
    public async Task A_device_the_server_refuses_says_how_many_movements_it_lost()
    {
        await Outbox.QueueAsync(Movement(), Member.MemberId, Now);
        await Outbox.QueueAsync(Movement(12_000m), Member.MemberId, Now);
        SignIn.SetResult(new AuthResult(401, ""));

        var app = Open();

        app.WaitForAssertion(() => Assert.Contains("Se descartaron 2 movimientos sin enviar de este dispositivo.", app.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_device_refused_that_cant_clear_what_it_kept_says_so()
    {
        await Outbox.QueueAsync(Movement(), Member.MemberId, Now);
        _store.WriteFails = true;
        SignIn.SetResult(new AuthResult(401, ""));

        var app = Open();

        app.WaitForAssertion(() => Assert.Contains("No se pudieron borrar los movimientos sin enviar de este dispositivo.", app.Markup, StringComparison.Ordinal));
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public async Task A_browsers_401_is_always_the_servers()
    {
        var transport = Services.GetRequiredService<ISessionTransport>();
        SignIn.SetResult(new AuthResult(401, ""));
        Assert.True((await transport.SignInAsync()).Refused);
        SignIn.SetResult(SignedIn());
        Assert.False((await transport.SignInAsync()).Refused);
    }

    [Fact]
    public async Task An_app_that_just_has_no_token_it_can_read_keeps_what_it_kept()
    {
        Services.AddAppSession<MemoryTokenStore>(); // the Android app's sign-in, with no token stored (or one it can't read)
        await Outbox.QueueAsync(Movement(), Member.MemberId, Now);

        var app = Open();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public void The_browser_keeps_the_outbox_unless_an_app_says_where_before_or_after_the_screens()
    {
        var store = new MemoryOutboxStore();
        var before = new ServiceCollection().AddAppOutbox<MemoryOutboxStore>().AddBudgetUi(new Uri("https://budget.example/"));
        var after = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/")).AddAppOutbox<MemoryOutboxStore>();
        var none = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/"));

        Assert.Equal(typeof(MemoryOutboxStore), Assert.Single(before, s => s.ServiceType == typeof(IOutboxStore)).ImplementationType);
        Assert.Equal(typeof(MemoryOutboxStore), Assert.Single(after, s => s.ServiceType == typeof(IOutboxStore)).ImplementationType);
        Assert.Equal(typeof(IndexedDbOutboxStore), Assert.Single(none, s => s.ServiceType == typeof(IOutboxStore)).ImplementationType);
        store.Dispose();
    }
}
