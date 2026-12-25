using System.Net;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using static BudgetManager.Ui.Tests.Outbox.MovementOutboxTests;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>Sending new movements and the outbox (D6, #110): in order, what each answer means, and when it tries again.</summary>
public sealed class OutboxSenderTests : UiTestContext
{
    private const string MovementsPath = "api/movements";
    private const string SavedBeforeText = "Este movimiento ya se había guardado, sin tus últimos cambios. Búscalo en la lista para editarlo.";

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

    // ---- The queue

    [Fact]
    public async Task Starting_sends_the_queue_oldest_first_takes_each_out_once_saved_and_says_so_once()
    {
        var first = await QueueAsync();
        var second = await QueueAsync(12_000m);
        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        var sent = 0;
        Outbox.Sent += () => sent++;

        await sender.StartAsync();

        Assert.Equal([first.Id, second.Id], SentIds);
        Assert.Equal(first, Api.Body<MovementRequest>(Api.To(MovementsPath, "POST").First()));
        Assert.Empty(Outbox.Queue);
        Assert.Equal(1, sent);
        Assert.Null(Outbox.SendingNow);
    }

    [Fact]
    public async Task One_saved_before_as_it_is_is_taken_out_too()
    {
        var queued = await QueueAsync();
        Api.Raw(MovementsPath, HttpStatusCode.OK, JsonSerializer.Serialize(Saved(queued), ContractJson.Options), "POST");

        await (await SignedInAsync()).StartAsync();

        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task One_saved_before_with_other_values_waits_saying_so_to_be_discarded()
    {
        await QueueAsync();
        Api.Raw(MovementsPath, HttpStatusCode.Conflict, FakeApi.Problem("id"), "POST");

        await (await SignedInAsync()).StartAsync();

        var kept = Assert.Single(Outbox.Queue);
        Assert.Equal(SavedBeforeText, kept.Problem);
        Assert.False(kept.Correctable);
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

        Assert.All(Outbox.Queue, q => Assert.Equal(0, q.Failures)); // no answer isn't counted against it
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
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task The_server_out_of_reach_behind_its_proxy_counts_as_no_signal(HttpStatusCode status)
    {
        await QueueAsync();
        Api.Respond(MovementsPath, status, "POST");
        var sender = await SignedInAsync();

        await sender.StartAsync();
        for (var i = 0; i < 6; i++)
        {
            Services.GetRequiredService<AppFocus>().OnReturned(); // app switches during an outage
            await Until(() => SentIds.Count == i + 2);
        }

        var kept = Assert.Single(Outbox.Queue);
        Assert.True(kept.Waiting); // never parked for it
        Assert.Equal(0, kept.Failures);
    }

    [Fact]
    public async Task A_send_that_finds_another_under_way_tries_again_shortly()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        using var tab = new MovementOutbox(_store); // another tab, holding the turn
        var release = new TaskCompletionSource();
        var holding = tab.TrySendTurnAsync(() => release.Task);

        await sender.StartAsync();
        Assert.Empty(SentIds);
        release.SetResult();
        await holding;
        Clock.Advance(TimeSpan.FromSeconds(30));

        await Until(() => SentIds.Count == 1);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Forbidden)] // not what the API answers a new movement: a proxy's, say
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task An_error_keeps_it_counted_and_after_five_in_a_row_it_waits_so_the_rest_is_sent(HttpStatusCode status)
    {
        var stuck = await QueueAsync();
        var next = await QueueAsync(12_000m);
        Api.Respond(MovementsPath, status, "POST");
        var sender = await SignedInAsync();
        await sender.StartAsync();
        Assert.Equal(1, Outbox.Queue[0].Failures);
        Assert.True(Outbox.Queue[0].Waiting);

        var tries = 1;
        foreach (var wait in new[] { 30, 60, 120 })
        {
            Clock.Advance(TimeSpan.FromSeconds(wait));
            tries++;
            await Until(() => SentIds.Count(id => id == stuck.Id) == tries);
        }

        Assert.Equal(4, Outbox.Queue[0].Failures);
        Api.Answer(MovementsPath, Saved(next), "POST", HttpStatusCode.Created);
        Api.FailOnce(MovementsPath, status, "POST");
        Clock.Advance(TimeSpan.FromSeconds(240));

        await Until(() => Outbox.Queue.Count == 1); // the fifth: it waits, and the next goes
        var waiting = Assert.Single(Outbox.Queue);
        Assert.Equal(stuck, waiting.Request);
        Assert.Equal("El servidor no lo aceptó. Corrígelo o descártalo.", waiting.Problem);
        Assert.True(waiting.Correctable);
    }

    [Fact]
    public async Task The_sign_in_not_working_keeps_it_uncounted()
    {
        await QueueAsync();
        Api.Respond(MovementsPath, HttpStatusCode.Unauthorized, "POST");

        await (await SignedInAsync()).StartAsync();

        var kept = Assert.Single(Outbox.Queue);
        Assert.True(kept.Waiting);
        Assert.Equal(0, kept.Failures);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "rubroId", "Ese rubro se archivó mientras tanto: elige otro.")]
    [InlineData(HttpStatusCode.BadRequest, "amount", MovementLabels.AmountRule)]
    [InlineData(HttpStatusCode.Conflict, null, "El movimiento se eliminó mientras se guardaba. Revisa la lista y vuelve a agregarlo si hace falta.")]
    public async Task A_refused_one_waits_with_why_to_be_corrected_and_the_rest_is_sent(HttpStatusCode status, string? field, string why)
    {
        var refused = await QueueAsync();
        var next = await QueueAsync(12_000m);
        Api.FailOnce(MovementsPath, status, "POST", FakeApi.Problem(field));
        Api.Answer(MovementsPath, Saved(next), "POST", HttpStatusCode.Created);

        await (await SignedInAsync()).StartAsync();

        var waiting = Assert.Single(Outbox.Queue);
        Assert.Equal(refused, waiting.Request);
        Assert.Equal(why, waiting.Problem);
        Assert.True(waiting.Correctable);
        Assert.Equal([refused.Id, next.Id], SentIds);
    }

    [Fact]
    public async Task One_logged_by_someone_else_on_this_device_isnt_sent()
    {
        await QueueAsync(member: Guid.CreateVersion7());

        await (await SignedInAsync()).StartAsync();

        var kept = Assert.Single(Outbox.Queue);
        Assert.Equal("Lo registró otra persona en este dispositivo.", kept.Problem);
        Assert.False(kept.Correctable);
        Assert.Empty(SentIds);
    }

    [Fact]
    public async Task A_waiting_refused_one_isnt_sent_again()
    {
        var refused = await QueueAsync();
        await Outbox.ParkAsync(refused.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));

        await (await SignedInAsync()).StartAsync();

        Assert.Empty(SentIds);
    }

    [Fact]
    public async Task Not_signed_in_nothing_is_sent_and_signing_in_again_starts_it()
    {
        await QueueAsync();
        Api.Answer(MovementsPath, Saved(Outbox.Queue[0].Request), "POST", HttpStatusCode.Created);

        await Sender.StartAsync();
        Assert.Empty(SentIds);

        await (await SignedInAsync()).StartAsync(); // signed in: started again
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task A_send_that_cant_read_the_queue_sends_nothing_from_an_older_copy_and_tries_again_later()
    {
        var discarded = await QueueAsync();
        var kept = await QueueAsync(12_000m);
        await Outbox.LoadAsync(); // this tab's copy holds both
        using (var otherTab = new MovementOutbox(_store))
        {
            Assert.True(await otherTab.RemoveAsync(discarded.Id!.Value)); // discarded there
        }

        _store.Fails = new IOException("A tab is stuck");
        Api.Answer(MovementsPath, Saved(kept), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();

        await sender.StartAsync();
        Assert.Empty(SentIds); // not the discarded one, from the copy read before
        _store.Fails = null;
        Clock.Advance(TimeSpan.FromSeconds(30));

        await Until(() => SentIds.Count == 1);
        Assert.Equal([kept.Id], SentIds);
    }

    [Fact]
    public async Task One_send_at_a_time_and_the_one_being_sent_is_known()
    {
        var first = await QueueAsync();
        var held = Api.Hold(MovementsPath, "POST");
        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        var sending = sender.StartAsync();
        await Until(() => SentIds.Count == 1);
        Assert.Equal(first.Id, Outbox.SendingNow);

        var sent = 0;
        Outbox.Sent += () => sent++;

        await sender.SendAsync(); // already under way: returns at once
        await using var other = Services.CreateAsyncScope(); // another screen container's sender
        await other.ServiceProvider.GetRequiredService<OutboxSender>().SendAsync();

        Assert.Single(SentIds);
        Assert.Equal(first.Id, Outbox.SendingNow); // the send under way's, untouched
        held.SetResult();
        await sending;
        Assert.Equal(1, sent); // and its news kept
        Assert.Empty(Outbox.Queue);
        Assert.Null(Outbox.SendingNow);
    }

    [Fact]
    public async Task Once_started_a_new_queued_one_the_connection_back_or_the_app_returning_sends()
    {
        var sender = await SignedInAsync();
        await sender.StartAsync();
        Api.Unreachable(MovementsPath, "POST");

        await QueueAsync(); // sent at once
        await Until(() => SentIds.Count == 1);
        Services.GetRequiredService<AppFocus>().OnReturned();
        await Until(() => SentIds.Count == 2);
        Services.GetRequiredService<AppFocus>().OnReturned();
        await Until(() => SentIds.Count == 3);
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
        Api.Raw(MovementsPath, HttpStatusCode.Conflict, FakeApi.Problem("rubroId"), "POST");
        _store.WriteFails = true;

        await (await SignedInAsync()).StartAsync();

        Assert.True(Assert.Single(Outbox.Queue).Waiting);
        Assert.Single(SentIds);
    }

    [Fact]
    public async Task A_store_that_throws_doesnt_stop_it_trying_again()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        await sender.StartAsync();
        Assert.Single(SentIds);
        _store.Fails = new InvalidOperationException("Platform failure");
        Clock.Advance(TimeSpan.FromSeconds(30));
        await Task.Delay(30, Xunit.TestContext.Current.CancellationToken);
        Assert.Single(SentIds); // the queue couldn't be read: nothing sent from the copy read before

        _store.Fails = null;
        Clock.Advance(TimeSpan.FromSeconds(60));

        await Until(() => SentIds.Count == 2); // and it tried again
    }

    [Fact]
    public async Task An_unexpected_failure_while_sending_is_tried_again_later()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        Api.During = path => _ = path == MovementsPath ? throw new InvalidOperationException("A bug") : 0; // not a network failure: thrown through

        await sender.StartAsync(); // doesn't throw
        Api.During = null;
        Clock.Advance(TimeSpan.FromSeconds(30));

        await Until(() => SentIds.Count == 2);
    }

    [Fact]
    public async Task A_timed_try_runs_on_the_screens_own_context()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        var context = new CountingContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            await sender.StartAsync(); // started on it
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        Clock.Advance(TimeSpan.FromSeconds(30));

        await Until(() => SentIds.Count == 2);
        Assert.Equal(1, context.Posts);
    }

    private AppConnection Connection => Services.GetRequiredService<AppConnection>();

    [Fact]
    public async Task The_connection_coming_back_sends_once_settled_on_the_screens_own_context()
    {
        var first = await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        var context = new CountingContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            await sender.StartAsync(); // kept: no answer
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        await Task.Run(Connection.OnBack, Xunit.TestContext.Current.CancellationToken); // told on another thread
        Clock.Advance(AppConnection.Settle - TimeSpan.FromMilliseconds(1));
        Assert.Single(SentIds); // not yet: the network may not carry requests at once
        Clock.Advance(TimeSpan.FromMilliseconds(1));

        await Until(() => Outbox.Queue.Count == 0);
        Assert.Equal(1, context.Posts);
    }

    [Fact]
    public async Task The_connection_coming_back_starts_the_waits_over_in_place_of_the_one_set()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        await sender.StartAsync(); // no answer: next in 30 s
        Clock.Advance(TimeSpan.FromSeconds(30));
        await Until(() => SentIds.Count == 2); // no answer again: next in a minute (at 1:30)

        Connection.OnBack();
        Clock.Advance(AppConnection.Settle);
        await Until(() => SentIds.Count == 3); // no answer yet: the waits started over, next in 30 s
        Clock.Advance(TimeSpan.FromSeconds(30));
        await Until(() => SentIds.Count == 4); // next in a minute
        Clock.Advance(TimeSpan.FromSeconds(30)); // past 1:30, when the wait set before would have sent
        await Task.Delay(30, Xunit.TestContext.Current.CancellationToken);

        Assert.Equal(4, SentIds.Count);
    }

    [Fact]
    public async Task A_send_under_way_when_the_connection_comes_back_that_then_gets_no_answer_is_tried_again_as_shortly()
    {
        await QueueAsync();
        var held = Api.Hold(MovementsPath, "POST"); // its request hangs, lost with the old network
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        var sending = sender.StartAsync();
        await Until(() => SentIds.Count == 1);

        Connection.OnBack();
        Clock.Advance(AppConnection.Settle); // the send under way still holds the turn
        held.SetResult(); // then gets no answer
        await sending;
        Clock.Advance(AppConnection.Settle);

        await Until(() => SentIds.Count == 2); // not 30 s later
    }

    [Fact]
    public async Task The_connection_coming_back_with_no_try_set_sends_what_another_tab_kept()
    {
        var sender = await SignedInAsync();
        await sender.StartAsync(); // nothing to send: no try set
        using var otherTab = new MovementOutbox(_store);
        var kept = Movement();
        Assert.True(await otherTab.QueueAsync(kept, Member.MemberId, Now)); // its own sender, offline, kept it
        Api.Answer(MovementsPath, Saved(kept), "POST", HttpStatusCode.Created);

        Connection.OnBack();
        Clock.Advance(AppConnection.Settle);

        await Until(() => SentIds.Count == 1);
        Assert.Equal([kept.Id], SentIds);
    }

    [Fact]
    public async Task Closed_while_sending_it_stops_before_the_next_one()
    {
        var first = await QueueAsync();
        await QueueAsync(12_000m);
        var held = Api.Hold(MovementsPath, "POST");
        Api.Answer(MovementsPath, Saved(first), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        var sending = sender.StartAsync();
        await Until(() => SentIds.Count == 1);

        sender.Dispose(); // its screens' container closed
        held.SetResult();
        await sending;

        Assert.Single(SentIds); // the second waits for the next sender
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public async Task Once_disposed_the_connection_coming_back_sends_nothing()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        await sender.StartAsync();

        sender.Dispose();
        Connection.OnBack();
        Clock.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(30, Xunit.TestContext.Current.CancellationToken);

        Assert.Single(SentIds);
    }

    // A screens' context: runs what is posted to it, counting.
    private sealed class CountingContext : SynchronizationContext
    {
        public int Posts { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            Posts++;
            d(state);
        }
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
        Services.GetRequiredService<AppFocus>().OnReturned();
        await sender.SendAsync();
        await Task.Delay(30, Xunit.TestContext.Current.CancellationToken);

        Assert.Single(SentIds);
    }

    [Fact]
    public async Task Disposed_without_starting_it_listens_to_nothing()
    {
        var sender = await SignedInAsync();

        sender.Dispose();
        Services.GetRequiredService<AppFocus>().OnReturned();

        Assert.Empty(SentIds);
    }

    [Fact]
    public async Task Nothing_sent_raises_nothing()
    {
        await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var sender = await SignedInAsync();
        var sent = 0;
        Outbox.Sent += () => sent++;

        await sender.StartAsync();

        Assert.Equal(0, sent);
    }

    // ---- A form's new movement (AddAsync)

    [Fact]
    public async Task A_new_movement_saved_is_the_servers_answer()
    {
        var request = Movement();
        Api.Answer(MovementsPath, Saved(request), "POST", HttpStatusCode.Created);

        var result = await (await SignedInAsync()).AddAsync(request);

        Assert.Equal(HttpStatusCode.Created, result.Status);
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task A_new_movement_without_an_answer_is_kept_for_whoever_logged_it()
    {
        Api.Unreachable(MovementsPath, "POST");
        var request = Movement();

        var result = await (await SignedInAsync()).AddAsync(request);

        Assert.IsType<KeptOnDevice>(result);
        Assert.True(result.Succeeded);
        var kept = Assert.Single(Outbox.Queue);
        Assert.Equal(request, kept.Request);
        Assert.Equal(Member.MemberId, kept.MemberId);
    }

    [Fact]
    public async Task A_new_movement_without_an_answer_is_kept_behind_the_ones_already_waiting()
    {
        var waiting = await QueueAsync();
        Api.Unreachable(MovementsPath, "POST");
        var request = Movement(12_000m);

        var result = await (await SignedInAsync()).AddAsync(request);

        Assert.IsType<KeptOnDevice>(result);
        Assert.Equal([waiting, request], Outbox.Queue.Select(q => q.Request));
    }

    [Fact]
    public async Task A_new_movement_with_a_server_error_isnt_kept()
    {
        Api.Respond(MovementsPath, HttpStatusCode.InternalServerError, "POST");

        var result = await (await SignedInAsync()).AddAsync(Movement());

        Assert.Equal(HttpStatusCode.InternalServerError, result.Status);
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task A_new_movement_without_an_answer_from_a_device_signed_out_meanwhile_isnt_kept()
    {
        var sender = await SignedInAsync();
        Api.Respond(MovementsPath, HttpStatusCode.Unauthorized, "POST");
        SignIn.SetResult(new AuthResult(401, "")); // the server refuses the device: signed out during the save

        var result = await sender.AddAsync(Movement());

        Assert.Null(result.Status);
        Assert.Null(Session.Me);
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task Without_being_signed_in_nothing_is_kept()
    {
        Api.Unreachable(MovementsPath, "POST");

        var result = await Sender.AddAsync(Movement());

        Assert.Null(result.Status);
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task A_correction_refused_again_waits_again_saying_why()
    {
        var refused = await QueueAsync();
        await Outbox.ParkAsync(refused.Id!.Value, ParkReason.NotTaken);
        Api.Raw(MovementsPath, HttpStatusCode.Conflict, FakeApi.Problem("rubroId"), "POST");

        var result = await (await SignedInAsync()).AddAsync(refused with { Amount = 50_000m });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        var waiting = Assert.Single(Outbox.Queue);
        Assert.Equal(ParkReason.Refused, waiting.Parked);
        Assert.Equal("Ese rubro se archivó mientras tanto: elige otro.", waiting.Problem);
        Assert.Equal(50_000m, waiting.Amount); // the values tried
    }

    [Fact]
    public async Task A_correction_saved_before_with_other_values_waits_to_be_discarded()
    {
        var refused = await QueueAsync();
        await Outbox.ParkAsync(refused.Id!.Value, ParkReason.NotTaken);
        Api.Raw(MovementsPath, HttpStatusCode.Conflict, FakeApi.Problem("id"), "POST");

        await (await SignedInAsync()).AddAsync(refused with { Amount = 50_000m });

        var waiting = Assert.Single(Outbox.Queue);
        Assert.Equal(ParkReason.SavedBefore, waiting.Parked);
        Assert.False(waiting.Correctable);
    }

    [Fact]
    public async Task A_correction_saved_that_the_device_cant_take_out_stays_as_saved_for_the_next_send()
    {
        var refused = await QueueAsync();
        await Outbox.ParkAsync(refused.Id!.Value, ParkReason.NotTaken);
        var corrected = refused with { Amount = 50_000m };
        Api.Answer(MovementsPath, Saved(corrected), "POST", HttpStatusCode.Created);
        var sender = await SignedInAsync();
        _store.WritesLeft = 1; // the correction is put back; the removal after saving fails

        var result = await sender.AddAsync(corrected);

        Assert.True(result.Succeeded);
        var kept = Assert.Single(Outbox.Queue);
        Assert.True(kept.Waiting); // to be sent: the next send finds it saved (its id), and takes it out
        Assert.Equal(corrected, kept.Request);
    }

    [Fact]
    public async Task Someone_elses_kept_movement_is_never_taken_over()
    {
        var theirs = await QueueAsync(member: Guid.CreateVersion7());
        await Outbox.ParkAsync(theirs.Id!.Value, ParkReason.LoggedByOther);
        Api.Unreachable(MovementsPath, "POST");

        var result = await (await SignedInAsync()).AddAsync(theirs with { Amount = 50_000m });

        Assert.Null(result.Status); // not kept for whoever is signed in
        var kept = Assert.Single(Outbox.Queue);
        Assert.Equal(theirs, kept.Request); // as it was
        Assert.Equal(ParkReason.LoggedByOther, kept.Parked);
    }

    [Fact]
    public async Task Not_signed_in_a_kept_one_is_neither_corrected_nor_kept_again()
    {
        var kept = await QueueAsync();
        await Outbox.ParkAsync(kept.Id!.Value, ParkReason.NotTaken);
        Api.Unreachable(MovementsPath, "POST");

        var result = await Sender.AddAsync(kept with { Amount = 50_000m }); // the session not started: no one signed in

        Assert.Null(result.Status);
        var still = Assert.Single(Outbox.Queue);
        Assert.Equal(kept, still.Request);
        Assert.Equal(ParkReason.NotTaken, still.Parked);
    }

    [Fact]
    public async Task A_correction_saved_goes_from_the_queue()
    {
        var refused = await QueueAsync();
        await Outbox.ParkAsync(refused.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        var corrected = refused with { Amount = 50_000m };
        Api.Answer(MovementsPath, Saved(corrected), "POST", HttpStatusCode.Created);

        var result = await (await SignedInAsync()).AddAsync(corrected);

        Assert.True(result.Succeeded);
        Assert.Empty(Outbox.Queue);
    }
}
