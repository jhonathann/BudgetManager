using System.Net;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using static BudgetManager.Ui.Tests.Outbox.MovementOutboxTests;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>Sending the outbox (D6, #110): in order, what each answer does, and when it tries again.</summary>
public sealed class OutboxSenderTests : UiTestContext
{
    private const string MovementsPath = "api/movements";

    private readonly MemoryOutboxStore _store = new();

    public OutboxSenderTests() => Services.AddSingleton<IOutboxStore>(_store);

    private MovementOutbox Outbox => Services.GetRequiredService<MovementOutbox>();

    private OutboxSender Sender => Services.GetRequiredService<OutboxSender>();

    private async Task<OutboxSender> SignedInAsync()
    {
        await Session.StartAsync();
        return Sender;
    }

    private async Task<MovementRequest> QueueAsync(decimal amount = 45_000m, Guid? member = null)
    {
        var request = Movement(amount);
        Assert.True(await Outbox.QueueAsync(request, member ?? Member.MemberId, Now));
        return request;
    }

    private static MovementResponse Saved(MovementRequest r) =>
        new(r.Id!.Value, r.RubroId!.Value, r.OccurredOn!.Value, r.Amount!.Value, r.Merchant, r.Note, MovementSource.Manual, Member.MemberId, Now, null);

    private List<Guid?> SentIds => [.. Api.To(MovementsPath, "POST").Select(r => Api.Body<MovementRequest>(r).Id)];

    // Waits for something the sender does on its own (a timer, an event), at most 10 seconds.
    private static async Task Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "It didn't happen.");
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Starting_sends_the_queue_oldest_first_and_takes_each_out_once_saved()
    {
        var first = await QueueAsync();
        var second = await QueueAsync(12_000m);
        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        var sent = 0;
        sender.Sent += () => sent++;

        await sender.StartAsync();

        Assert.Equal([first.Id, second.Id], SentIds);
        Assert.Equal(first, Api.Body<MovementRequest>(Api.To(MovementsPath, "POST").First()));
        Assert.Empty(Outbox.Queue);
        Assert.Equal(1, sent); // once, for the send
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)] // saved before: a resend saves nothing new
    [InlineData(HttpStatusCode.Conflict)] // saved before, and edited since
    public async Task One_saved_before_is_taken_out_too(HttpStatusCode status)
    {
        var queued = await QueueAsync();
        Api.Raw(MovementsPath, status, status == HttpStatusCode.OK ? System.Text.Json.JsonSerializer.Serialize(Saved(queued), BudgetManager.Contracts.ContractJson.Options) : FakeApi.Problem("id"), "POST");

        await (await SignedInAsync()).StartAsync();

        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task Without_an_answer_it_keeps_the_queue_and_tries_again_later_on_a_growing_wait()
    {
        var first = await QueueAsync();
        await QueueAsync(12_000m);
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();

        await sender.StartAsync();
        Assert.Equal([first.Id], SentIds); // stopped at the first: the rest waits too
        Assert.Equal(2, Outbox.Queue.Count);

        foreach (var (wait, tries) in new[] { (30, 2), (60, 3), (120, 4), (240, 5), (480, 6), (900, 7), (900, 8) })
        {
            Clock.Advance(TimeSpan.FromSeconds(wait - 1));
            await Task.Delay(30, Xunit.TestContext.Current.CancellationToken);
            Assert.Equal(tries - 1, SentIds.Count);
            Clock.Advance(TimeSpan.FromSeconds(1));
            await Until(() => SentIds.Count == tries);
        }

        Assert.Equal(2, Outbox.Queue.Count);
    }

    [Fact]
    public async Task Once_one_is_sent_the_wait_starts_again_from_30_seconds()
    {
        var first = await QueueAsync();
        Api.FailOnce(MovementsPath, HttpStatusCode.InternalServerError, "POST");
        Api.FailOnce(MovementsPath, HttpStatusCode.InternalServerError, "POST");
        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        await sender.StartAsync(); // fails
        Clock.Advance(TimeSpan.FromSeconds(30));
        await Until(() => SentIds.Count == 2); // fails again
        Clock.Advance(TimeSpan.FromSeconds(60));
        await Until(() => Outbox.Queue.Count == 0); // sent
        Api.Unreachable(MovementsPath, "POST");
        await QueueAsync(12_000m);
        await Until(() => SentIds.Count == 4); // queued: sent at once, no answer

        Clock.Advance(TimeSpan.FromSeconds(30));

        await Until(() => SentIds.Count == 5); // after 30 s again, not 2 minutes
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Unauthorized)] // the sign-in not working: not the movement's fault
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_server_or_sign_in_failure_keeps_it_to_try_again(HttpStatusCode status)
    {
        await QueueAsync();
        Api.Respond(MovementsPath, status, "POST");

        await (await SignedInAsync()).StartAsync();

        Assert.True(Assert.Single(Outbox.Queue).Waiting);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "rubroId", "Ese rubro se archivó mientras tanto: elige otro.")]
    [InlineData(HttpStatusCode.BadRequest, "amount", MovementLabels.AmountRule)]
    [InlineData(HttpStatusCode.Forbidden, null, "No puedes cambiar los movimientos.")]
    [InlineData(HttpStatusCode.NotFound, null, Refusal.Gone)]
    public async Task A_refused_one_waits_with_why_and_the_rest_is_sent(HttpStatusCode status, string? field, string why)
    {
        var refused = await QueueAsync();
        var next = await QueueAsync(12_000m);
        Api.FailOnce(MovementsPath, status, "POST", FakeApi.Problem(field));
        Api.Answer(MovementsPath, Saved(next), "POST", HttpStatusCode.Created);

        await (await SignedInAsync()).StartAsync();

        var waiting = Assert.Single(Outbox.Queue);
        Assert.Equal(refused, waiting.Request);
        Assert.Equal(why, waiting.Problem);
        Assert.Equal([refused.Id, next.Id], SentIds);
    }

    [Fact]
    public async Task One_logged_by_someone_else_on_this_device_isnt_sent()
    {
        await QueueAsync(member: Guid.CreateVersion7());

        await (await SignedInAsync()).StartAsync();

        Assert.Equal("Lo registró otra persona en este dispositivo.", Assert.Single(Outbox.Queue).Problem);
        Assert.Empty(SentIds);
    }

    [Fact]
    public async Task A_refused_one_isnt_sent_again()
    {
        var refused = await QueueAsync();
        await Outbox.RefuseAsync(refused.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro.");

        await (await SignedInAsync()).StartAsync();

        Assert.Empty(SentIds);
    }

    [Fact]
    public async Task Not_signed_in_nothing_is_sent()
    {
        await QueueAsync();

        await Sender.SendAsync();

        Assert.Empty(SentIds);
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public async Task One_send_at_a_time()
    {
        var first = await QueueAsync();
        var held = Api.Hold(MovementsPath, "POST");
        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        var sending = sender.StartAsync();
        await Until(() => SentIds.Count == 1);

        await sender.SendAsync(); // already under way: returns at once

        Assert.Single(SentIds);
        held.SetResult();
        await sending;
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task Once_started_a_new_queued_one_the_connection_back_or_the_app_returning_sends()
    {
        var sender = await SignedInAsync();
        await sender.StartAsync();
        Api.Unreachable(MovementsPath, "POST");

        await QueueAsync(); // sent at once
        await Until(() => SentIds.Count == 1);
        Outbox.ConnectionBack();
        await Until(() => SentIds.Count == 2);
        Services.GetRequiredService<AppFocus>().OnReturned();
        await Until(() => SentIds.Count == 3);

        await sender.StartAsync(); // once is enough
        Assert.Equal(3, SentIds.Count);
    }

    [Fact]
    public async Task When_the_device_cant_record_that_it_was_sent_it_tries_again_later()
    {
        var queued = await QueueAsync();
        Api.Answer(MovementsPath, Saved(queued), "POST", HttpStatusCode.Created);
        _store.WriteFails = true;
        var sender = await SignedInAsync();

        await sender.StartAsync();
        Assert.Single(Outbox.Queue); // still there
        Assert.Single(SentIds); // not sent again and again
        _store.WriteFails = false;
        Clock.Advance(TimeSpan.FromSeconds(30));

        await Until(() => Outbox.Queue.Count == 0); // the resend is saved once (its id), then taken out
        Assert.Equal(2, SentIds.Count);
    }

    [Fact]
    public async Task When_the_device_cant_record_a_refusal_it_tries_again_later()
    {
        await QueueAsync();
        Api.Respond(MovementsPath, HttpStatusCode.Forbidden, "POST");
        _store.WriteFails = true;

        await (await SignedInAsync()).StartAsync();

        Assert.True(Assert.Single(Outbox.Queue).Waiting);
        Assert.Single(SentIds);
    }

    [Fact]
    public async Task Once_disposed_it_stops()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        await sender.StartAsync();

        sender.Dispose();
        Clock.Advance(TimeSpan.FromMinutes(1));
        Outbox.ConnectionBack();
        await sender.SendAsync();
        await Task.Delay(30, Xunit.TestContext.Current.CancellationToken);

        Assert.Single(SentIds);
    }

    [Fact]
    public async Task Nothing_sent_raises_nothing()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        var sent = 0;
        sender.Sent += () => sent++;

        await sender.StartAsync();

        Assert.Equal(0, sent);
    }
}
