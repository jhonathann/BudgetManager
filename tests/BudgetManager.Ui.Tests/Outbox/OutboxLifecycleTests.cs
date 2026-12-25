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
        SignIn.SetResult(new AuthResult(401, "")); // revoked: the server's answer

        var app = Open();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        await Until(() => Outbox.Queue.Count == 0);
    }

    [Fact]
    public async Task A_device_that_just_has_no_token_it_can_read_keeps_what_it_kept()
    {
        await Outbox.QueueAsync(Movement(), Member.MemberId, Now);
        SignIn.SetResult(new AuthResult(401)); // the device's own: nothing to send (a token it can't read, say)

        var app = Open();

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public void An_app_says_where_it_keeps_its_outbox_before_or_after_the_screens()
    {
        var store = new MemoryOutboxStore();
        var before = new ServiceCollection().AddAppOutbox<MemoryOutboxStore>().AddBudgetUi(new Uri("https://budget.example/"));
        var after = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/")).AddAppOutbox<MemoryOutboxStore>();
        var none = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/"));

        Assert.Equal(typeof(MemoryOutboxStore), Assert.Single(before, s => s.ServiceType == typeof(IOutboxStore)).ImplementationType);
        Assert.Equal(typeof(MemoryOutboxStore), Assert.Single(after, s => s.ServiceType == typeof(IOutboxStore)).ImplementationType);
        Assert.Equal(typeof(NoOutboxStore), Assert.Single(none, s => s.ServiceType == typeof(IOutboxStore)).ImplementationType);
        store.Dispose();
    }
}
