using System.Net;
using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>The device's outbox (D6, #110): what it keeps, in what order, how it's stored, and what it does when its store fails.</summary>
public sealed class MovementOutboxTests : IDisposable
{
    private static readonly Guid Ana = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);

    private readonly MemoryOutboxStore _store = new();
    private readonly MovementOutbox _outbox;

    public MovementOutboxTests() => _outbox = new MovementOutbox(_store);

    public void Dispose()
    {
        _outbox.Dispose();
        _store.Dispose();
    }

    internal static MovementRequest Movement(decimal amount = 45_000m, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), Guid.CreateVersion7(), new DateOnly(2026, 12, 13), amount, "Éxito", null);

    private MovementOutbox Another() => new(_store); // another tab, sharing the store

    [Fact]
    public async Task A_queued_movement_is_kept_in_the_store_and_read_back_by_the_next_start()
    {
        var first = Movement();
        var second = Movement(12_000m);

        Assert.True(await _outbox.QueueAsync(first, Ana, Now));
        Assert.True(await _outbox.QueueAsync(second, Ana, Now.AddMinutes(1)));

        using var next = Another(); // the app started again
        await next.LoadAsync();
        Assert.Equal([first, second], next.Queue.Select(q => q.Request)); // oldest first
        Assert.Equal([Ana, Ana], next.Queue.Select(q => q.MemberId));
        Assert.Equal([Now, Now.AddMinutes(1)], next.Queue.Select(q => q.QueuedAt));
        Assert.All(next.Queue, q => Assert.True(q.Waiting));
        Assert.All(next.Queue, q => Assert.Null(q.Problem)); // nothing to say while it is still to be sent
    }

    [Fact]
    public async Task It_is_stored_in_its_own_format_which_a_later_app_still_reads()
    {
        var id = Guid.Parse("01940000-0000-7000-8000-000000000001");
        var rubro = Guid.Parse("01940000-0000-7000-8000-000000000002");
        var member = Guid.Parse("01940000-0000-7000-8000-000000000003");
        var stored = """{"version":1,"movements":[{"id":"01940000-0000-7000-8000-000000000001","rubroId":"01940000-0000-7000-8000-000000000002","occurredOn":"2026-12-13","amount":45000,"merchant":"\u00C9xito","note":null,"memberId":"01940000-0000-7000-8000-000000000003","queuedAt":"2026-12-13T15:00:00+00:00","parked":null,"refusedStatus":null,"refusedField":null,"failures":0}]}""";

        await _outbox.QueueAsync(new MovementRequest(id, rubro, new DateOnly(2026, 12, 13), 45_000m, "Éxito", null), member, Now);

        Assert.Equal(stored, _store.Text); // what's written: a change here changes what every device has
        using var later = Another();
        _store.Text = stored;
        await later.LoadAsync();
        Assert.Equal(new QueuedMovement(id, rubro, new DateOnly(2026, 12, 13), 45_000m, "Éxito", null, member, Now), Assert.Single(later.Queue));
    }

    [Fact]
    public async Task Merchant_and_note_are_kept_as_the_server_keeps_them()
    {
        var typed = new MovementRequest(Guid.CreateVersion7(), Guid.CreateVersion7(), new DateOnly(2026, 12, 13), 45_000m, " Éxito ", "");
        var tooLong = typed with { Id = Guid.CreateVersion7(), Merchant = new string('x', 201) };

        await _outbox.QueueAsync(typed, Ana, Now);
        await _outbox.QueueAsync(tooLong, Ana, Now);

        Assert.Equal("Éxito", _outbox.Queue[0].Merchant); // trimmed
        Assert.Null(_outbox.Queue[0].Note); // nothing left: none
        Assert.Equal(new string('x', 201), _outbox.Queue[1].Merchant); // one the server refuses: as typed, for it to say so
    }

    [Fact]
    public async Task Restoring_one_still_to_be_sent_says_to_send_it_and_a_parked_one_doesnt()
    {
        var waiting = Movement();
        var parked = Movement(12_000m);
        await _outbox.QueueAsync(waiting, Ana, Now);
        await _outbox.QueueAsync(parked, Ana, Now);
        await _outbox.ParkAsync(parked.Id!.Value, ParkReason.NotTaken);
        var entries = _outbox.Queue.ToList();
        await _outbox.ClearAsync();
        var sendSoon = 0;
        _outbox.SendSoon += () => sendSoon++;

        await _outbox.RestoreAsync(entries[1]);
        Assert.Equal(0, sendSoon);
        await _outbox.RestoreAsync(entries[0]);

        Assert.Equal(1, sendSoon);
    }

    [Fact]
    public async Task A_restore_with_no_one_listening_just_puts_it_back()
    {
        var waiting = Movement();
        await _outbox.QueueAsync(waiting, Ana, Now);
        var entry = _outbox.Queue[0];
        await _outbox.RemoveAsync(waiting.Id!.Value);

        Assert.True(await _outbox.RestoreAsync(entry));

        Assert.Equal(entry, Assert.Single(_outbox.Queue));
    }

    [Fact]
    public async Task One_refused_with_no_answer_kept_says_it_couldnt_be_added()
    {
        var request = Movement();
        await _outbox.QueueAsync(request, Ana, Now);

        await _outbox.ParkAsync(request.Id!.Value, ParkReason.Refused);

        Assert.Equal("No se pudo agregar el movimiento. Inténtalo de nuevo.", Assert.Single(_outbox.Queue).Problem);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("rubro")]
    [InlineData("day")]
    [InlineData("amount")]
    [InlineData("merchant")]
    [InlineData("note")]
    [InlineData("none")]
    public void It_is_saved_as_kept_only_with_every_value_the_same(string differs)
    {
        var kept = QueuedMovement.From(Movement() with { Note = "Con Luis" }, Ana, Now);
        var saved = new MovementResponse(kept.Id, kept.RubroId, kept.OccurredOn, kept.Amount, kept.Merchant, kept.Note,
            BudgetManager.Domain.Movements.MovementSource.Manual, Ana, Now, null);
        saved = differs switch
        {
            "id" => saved with { Id = Guid.CreateVersion7() },
            "rubro" => saved with { RubroId = Guid.CreateVersion7() },
            "day" => saved with { OccurredOn = saved.OccurredOn.AddDays(1) },
            "amount" => saved with { Amount = saved.Amount + 1 },
            "merchant" => saved with { Merchant = "Otro" },
            "note" => saved with { Note = null },
            _ => saved,
        };

        Assert.Equal(differs == "none", kept.IsSavedAs(saved));
    }

    [Fact]
    public async Task A_restore_the_store_cant_keep_says_so_and_sends_nothing()
    {
        var waiting = Movement();
        await _outbox.QueueAsync(waiting, Ana, Now);
        var entry = _outbox.Queue[0];
        await _outbox.RemoveAsync(waiting.Id!.Value);
        _store.WriteFails = true;
        var sendSoon = 0;
        _outbox.SendSoon += () => sendSoon++;

        Assert.False(await _outbox.RestoreAsync(entry));

        Assert.Equal(0, sendSoon);
    }

    [Theory]
    [InlineData(ParkReason.Refused, "Ese rubro se archivó mientras tanto: elige otro.", true)]
    [InlineData(ParkReason.SavedBefore, "Este movimiento ya se había guardado, sin tus últimos cambios. Búscalo en la lista para editarlo.", false)]
    [InlineData(ParkReason.NotTaken, "El servidor no lo aceptó. Corrígelo o descártalo.", true)]
    [InlineData(ParkReason.LoggedByOther, "Lo registró otra persona en este dispositivo.", false)]
    public async Task Why_one_waits_is_kept_as_a_reason_and_worded_when_shown(ParkReason reason, string problem, bool correctable)
    {
        var request = Movement();
        await _outbox.QueueAsync(request, Ana, Now);

        await _outbox.ParkAsync(request.Id!.Value, reason, new ApiResult(HttpStatusCode.Conflict, "rubroId"));

        var parked = Assert.Single(_outbox.Queue);
        Assert.Equal(problem, parked.Problem);
        Assert.Equal(correctable, parked.Correctable);
        Assert.Contains("\"parked\":", _store.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(problem, _store.Text, StringComparison.Ordinal); // the reason, not its wording
    }

    [Fact]
    public async Task Two_tabs_sharing_the_store_dont_write_over_each_other()
    {
        using var tab = Another();
        await tab.LoadAsync(); // read before the first tab kept anything
        var first = Movement();
        var second = Movement(12_000m);

        await _outbox.QueueAsync(first, Ana, Now);
        await tab.QueueAsync(second, Ana, Now.AddMinutes(1));
        await _outbox.RemoveAsync(first.Id!.Value);

        await _outbox.LoadAsync();
        Assert.Equal([second], _outbox.Queue.Select(q => q.Request)); // the second tab's is still there
    }

    [Fact]
    public async Task Queuing_one_already_queued_replaces_it_where_it_was()
    {
        var first = Movement();
        var second = Movement(12_000m);
        await _outbox.QueueAsync(first, Ana, Now);
        await _outbox.QueueAsync(second, Ana, Now.AddMinutes(1));
        await _outbox.ParkAsync(first.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));

        var corrected = first with { Amount = 50_000m };
        await _outbox.QueueAsync(corrected, Ana, Now.AddMinutes(5));

        Assert.Equal([corrected, second], _outbox.Queue.Select(q => q.Request)); // in its place, refusal gone
        Assert.True(_outbox.Queue[0].Waiting);
        Assert.Equal(Now, _outbox.Queue[0].QueuedAt);
    }

    [Fact]
    public async Task A_parked_movement_waits_with_why_and_a_removed_one_goes()
    {
        var first = Movement();
        var second = Movement(12_000m);
        await _outbox.QueueAsync(first, Ana, Now);
        await _outbox.QueueAsync(second, Ana, Now);

        Assert.True(await _outbox.ParkAsync(first.Id!.Value, ParkReason.LoggedByOther));
        Assert.True(await _outbox.RemoveAsync(second.Id!.Value));

        using var next = Another();
        await next.LoadAsync();
        var kept = Assert.Single(next.Queue);
        Assert.False(kept.Waiting);
        Assert.False(kept.Correctable);
        Assert.Equal("Lo registró otra persona en este dispositivo.", kept.Problem);
    }

    [Fact]
    public async Task Failed_sends_are_counted_on_the_device()
    {
        var first = Movement();
        await _outbox.QueueAsync(first, Ana, Now);

        await _outbox.FailedAsync(first.Id!.Value);
        await _outbox.FailedAsync(first.Id!.Value);

        using var next = Another();
        await next.LoadAsync();
        Assert.Equal(2, Assert.Single(next.Queue).Failures);
    }

    [Fact]
    public async Task A_discarded_one_is_put_back_as_it_was_in_its_place()
    {
        var first = Movement();
        var second = Movement(12_000m);
        var third = Movement(3_000m);
        await _outbox.QueueAsync(first, Ana, Now);
        await _outbox.QueueAsync(second, Ana, Now.AddMinutes(1));
        await _outbox.QueueAsync(third, Ana, Now.AddMinutes(2));
        await _outbox.ParkAsync(second.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        var discarded = _outbox.Queue[1];
        await _outbox.RemoveAsync(second.Id!.Value);

        Assert.True(await _outbox.RestoreAsync(discarded));
        Assert.True(await _outbox.RestoreAsync(discarded)); // there already: nothing more

        Assert.Equal([first, second, third], _outbox.Queue.Select(q => q.Request));
        Assert.Equal(discarded, _outbox.Queue[1]); // its refusal too
        await _outbox.RemoveAsync(third.Id!.Value);
        var last = _outbox.Queue[1];
        await _outbox.RemoveAsync(second.Id!.Value);
        await _outbox.RestoreAsync(last); // the newest: at the end
        Assert.Equal([first, second], _outbox.Queue.Select(q => q.Request));
    }

    [Fact]
    public async Task Clearing_empties_it()
    {
        await _outbox.QueueAsync(Movement(), Ana, Now);

        Assert.Equal(1, await _outbox.ClearAsync());
        Assert.Equal(0, await _outbox.ClearAsync()); // empty already: nothing to write

        Assert.Empty(_outbox.Queue);
        Assert.Equal(2, _store.Writes);
    }

    [Fact]
    public async Task Changing_one_not_queued_changes_nothing()
    {
        var first = Movement();
        await _outbox.QueueAsync(first, Ana, Now);

        Assert.True(await _outbox.ParkAsync(Guid.CreateVersion7(), ParkReason.NotTaken));
        Assert.True(await _outbox.FailedAsync(Guid.CreateVersion7()));
        Assert.True(await _outbox.RemoveAsync(Guid.CreateVersion7()));

        Assert.True(Assert.Single(_outbox.Queue).Waiting);
        Assert.Equal(1, _store.Writes);
    }

    [Fact]
    public async Task When_the_store_fails_nothing_changes_and_it_says_so()
    {
        var first = Movement();
        await _outbox.QueueAsync(first, Ana, Now);
        _store.WriteFails = true;

        Assert.False(await _outbox.QueueAsync(Movement(), Ana, Now));
        Assert.False(await _outbox.RemoveAsync(first.Id!.Value));
        Assert.False(await _outbox.ParkAsync(first.Id!.Value, ParkReason.NotTaken));

        Assert.True(Assert.Single(_outbox.Queue).Waiting); // as it was
    }

    [Theory]
    [InlineData("io")]
    [InlineData("platform")] // what a platform's store might throw: not an IOException, still not the app's end
    public async Task A_store_that_fails_to_read_keeps_nothing_and_a_passing_failure_clears_itself(string kind)
    {
        await _outbox.QueueAsync(Movement(), Ana, Now);
        _store.Fails = kind == "io" ? new IOException("busy") : new InvalidOperationException("busy");

        Assert.False(await _outbox.QueueAsync(Movement(), Ana, Now));
        _store.Fails = null;

        Assert.True(await _outbox.QueueAsync(Movement(), Ana, Now));
        Assert.Equal(2, _outbox.Queue.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"version":2,"movements":[]}""")] // a later app's format
    [InlineData("""{"version":1}""")]
    [InlineData("null")]
    [InlineData("""{"version":1,"movements":[null]}""")]
    [InlineData("""{"version":1,"movements":[{"id":"01940000-0000-7000-8000-000000000001","amount":5}]}""")] // incomplete
    public async Task A_queue_it_cant_read_shows_as_empty_and_is_never_written_over(string text)
    {
        _store.Text = text;

        await _outbox.LoadAsync();
        Assert.Empty(_outbox.Queue);
        Assert.False(await _outbox.QueueAsync(Movement(), Ana, Now));
        Assert.Null(await _outbox.ClearAsync());

        Assert.Equal(text, _store.Text);
        Assert.Equal(0, _store.Writes);
    }

    [Fact]
    public async Task An_app_without_an_outbox_keeps_nothing()
    {
        using var none = new MovementOutbox(new NoOutboxStore());

        Assert.False(await none.QueueAsync(Movement(), Ana, Now));
        await none.LoadAsync();
        Assert.Empty(none.Queue);
        Assert.True(await none.TrySendTurnAsync(() => Task.CompletedTask));
    }

    [Fact]
    public async Task It_has_the_store_watch_the_connection_once_and_says_when_it_comes_back()
    {
        var reconnected = 0;
        _outbox.Reconnected += () => reconnected++;

        await _outbox.WatchConnectionAsync();
        await _outbox.WatchConnectionAsync(); // another container started: still one watch
        _store.Back!();

        Assert.Equal(1, _store.Watches);
        Assert.Equal(1, reconnected);
    }

    [Fact]
    public async Task A_store_that_cant_watch_the_connection_changes_nothing()
    {
        _store.WatchFails = new IOException("No connectivity service");

        await _outbox.WatchConnectionAsync(); // doesn't throw: the waits and the app's return still send
        await _outbox.WatchConnectionAsync();

        Assert.Equal(1, _store.Watches);
    }

    [Fact]
    public async Task An_app_without_an_outbox_watches_nothing() =>
        await new NoOutboxStore().WatchConnectionAsync(() => Assert.Fail("Nothing to send."));

    [Fact]
    public async Task It_says_when_the_queue_changed_when_to_send_and_who_is_being_sent()
    {
        var changed = 0;
        var sendSoon = 0;
        var sent = 0;
        _outbox.Changed += () => changed++;
        _outbox.SendSoon += () => sendSoon++;
        _outbox.Sent += () => sent++;
        var first = Movement();

        await _outbox.QueueAsync(first, Ana, Now); // changed, and worth sending
        _outbox.SendingNowIs(first.Id); // changed
        Assert.Equal(first.Id, _outbox.SendingNow);
        _outbox.ReportSent();
        _store.WriteFails = true;
        await _outbox.RemoveAsync(first.Id!.Value); // failed: nothing changed

        Assert.Equal(2, changed);
        Assert.Equal(1, sendSoon);
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task Loading_reads_the_latest_queue_each_time()
    {
        await _outbox.LoadAsync();
        using var tab = Another();
        await tab.QueueAsync(Movement(), Ana, Now);

        await _outbox.LoadAsync();

        Assert.Single(_outbox.Queue);
    }

    [Fact]
    public async Task One_send_at_a_time_for_the_device()
    {
        var release = new TaskCompletionSource();
        var sending = _outbox.TrySendTurnAsync(() => release.Task);

        Assert.False(await _outbox.TrySendTurnAsync(() => Task.CompletedTask)); // the same process
        using var tab = Another();
        Assert.False(await tab.TrySendTurnAsync(() => Task.CompletedTask)); // another tab, through the store
        release.SetResult();
        Assert.True(await sending);
        Assert.True(await tab.TrySendTurnAsync(() => Task.CompletedTask));
    }
}
