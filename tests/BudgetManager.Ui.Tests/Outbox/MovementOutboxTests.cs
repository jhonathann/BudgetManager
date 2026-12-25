using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Outbox;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>The device's outbox (D6, #110): what it keeps, in what order, and what it does when its store fails.</summary>
public sealed class MovementOutboxTests : IDisposable
{
    private static readonly Guid Ana = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);

    private readonly MemoryOutboxStore _store = new();
    private readonly MovementOutbox _outbox;

    public MovementOutboxTests() => _outbox = new MovementOutbox(_store);

    public void Dispose() => _outbox.Dispose();

    internal static MovementRequest Movement(decimal amount = 45_000m, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), Guid.CreateVersion7(), new DateOnly(2026, 12, 13), amount, "Éxito", null);

    [Fact]
    public async Task A_queued_movement_is_kept_in_the_store_and_read_back_by_the_next_start()
    {
        var first = Movement();
        var second = Movement(12_000m);

        Assert.True(await _outbox.QueueAsync(first, Ana, Now));
        Assert.True(await _outbox.QueueAsync(second, Ana, Now.AddMinutes(1)));

        using var next = new MovementOutbox(_store); // the app started again
        await next.LoadAsync();
        Assert.Equal([first, second], next.Queue.Select(q => q.Request)); // oldest first
        Assert.Equal([Ana, Ana], next.Queue.Select(q => q.MemberId));
        Assert.Equal([Now, Now.AddMinutes(1)], next.Queue.Select(q => q.QueuedAt));
        Assert.All(next.Queue, q => Assert.True(q.Waiting));
    }

    [Fact]
    public async Task Queuing_one_already_queued_replaces_it_where_it_was()
    {
        var first = Movement();
        var second = Movement(12_000m);
        await _outbox.QueueAsync(first, Ana, Now);
        await _outbox.QueueAsync(second, Ana, Now.AddMinutes(1));
        await _outbox.RefuseAsync(first.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro.");

        var corrected = first with { Amount = 50_000m };
        await _outbox.QueueAsync(corrected, Ana, Now.AddMinutes(5));

        Assert.Equal([corrected, second], _outbox.Queue.Select(q => q.Request)); // in its place, refusal gone
        Assert.True(_outbox.Queue[0].Waiting);
        Assert.Equal(Now, _outbox.Queue[0].QueuedAt);
    }

    [Fact]
    public async Task A_refused_movement_waits_with_why_and_a_removed_one_goes()
    {
        var first = Movement();
        var second = Movement(12_000m);
        await _outbox.QueueAsync(first, Ana, Now);
        await _outbox.QueueAsync(second, Ana, Now);

        Assert.True(await _outbox.RefuseAsync(first.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro."));
        Assert.True(await _outbox.RemoveAsync(second.Id!.Value));

        var kept = Assert.Single(_outbox.Queue);
        Assert.False(kept.Waiting);
        Assert.Equal("Ese rubro se archivó mientras tanto: elige otro.", kept.Problem);
        using var next = new MovementOutbox(_store);
        await next.LoadAsync();
        Assert.Equal("Ese rubro se archivó mientras tanto: elige otro.", Assert.Single(next.Queue).Problem);
    }

    [Fact]
    public async Task Refusing_or_removing_one_not_queued_changes_nothing()
    {
        var first = Movement();
        await _outbox.QueueAsync(first, Ana, Now);

        Assert.True(await _outbox.RefuseAsync(Guid.CreateVersion7(), "x"));
        Assert.True(await _outbox.RemoveAsync(Guid.CreateVersion7()));

        Assert.True(Assert.Single(_outbox.Queue).Waiting);
    }

    [Fact]
    public async Task When_the_store_fails_nothing_changes_and_it_says_so()
    {
        var first = Movement();
        await _outbox.QueueAsync(first, Ana, Now);
        _store.WriteFails = true;

        Assert.False(await _outbox.QueueAsync(Movement(), Ana, Now));
        Assert.False(await _outbox.RemoveAsync(first.Id!.Value));
        Assert.False(await _outbox.RefuseAsync(first.Id!.Value, "x"));

        Assert.True(Assert.Single(_outbox.Queue).Waiting); // as it was
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"version":2,"movements":[]}""")] // a later app's format
    [InlineData("""{"version":1}""")]
    [InlineData("null")]
    public async Task A_queue_it_cant_read_shows_as_empty_and_is_never_written_over(string text)
    {
        _store.Text = text;

        await _outbox.LoadAsync();
        Assert.Empty(_outbox.Queue);
        Assert.False(await _outbox.QueueAsync(Movement(), Ana, Now));

        Assert.Equal(text, _store.Text);
        Assert.Equal(0, _store.Writes);
    }

    [Fact]
    public async Task A_store_that_cant_be_read_is_never_written_over()
    {
        _store.ReadFails = true;

        Assert.False(await _outbox.QueueAsync(Movement(), Ana, Now));

        Assert.Equal(0, _store.Writes);
    }

    [Fact]
    public async Task An_app_without_an_outbox_keeps_nothing()
    {
        using var none = new MovementOutbox(new NoOutboxStore());

        Assert.False(await none.QueueAsync(Movement(), Ana, Now));
        Assert.Empty(none.Queue);
    }

    [Fact]
    public async Task It_says_when_the_queue_changed_and_when_to_send()
    {
        var changed = 0;
        var sendSoon = 0;
        _outbox.Changed += () => changed++;
        _outbox.SendSoon += () => sendSoon++;
        var first = Movement();

        await _outbox.QueueAsync(first, Ana, Now); // changed, and worth sending
        await _outbox.RefuseAsync(first.Id!.Value, "x"); // changed
        _outbox.ConnectionBack(); // worth sending
        _store.WriteFails = true;
        await _outbox.RemoveAsync(first.Id!.Value); // failed: nothing changed

        Assert.Equal(2, changed);
        Assert.Equal(2, sendSoon);
    }

    [Fact]
    public void Until_loaded_the_queue_is_empty()
    {
        _store.Text = "anything";

        Assert.Empty(_outbox.Queue);
    }

    [Fact]
    public async Task Loading_reads_the_store_once()
    {
        _store.Text = """{"version":1,"movements":[]}""";
        await _outbox.LoadAsync();
        _store.Text = "changed elsewhere";

        await _outbox.LoadAsync();

        Assert.True(await _outbox.QueueAsync(Movement(), Ana, Now)); // read before: not the new text
    }
}
