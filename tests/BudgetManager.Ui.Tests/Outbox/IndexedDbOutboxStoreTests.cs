using BudgetManager.Ui.Outbox;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>
/// The web app's outbox store (D6, #110): what it asks of outbox.js, what it answers when called back, and that the
/// script's failures are the store's (an IOException). The script itself runs in the browser tests (D31).
/// </summary>
public sealed class IndexedDbOutboxStoreTests : UiTestContext
{
    private readonly BunitJSModuleInterop _module;
    private readonly IndexedDbOutboxStore _store;

    public IndexedDbOutboxStoreTests()
    {
        _module = JSInterop.SetupModule(IndexedDbOutboxStore.Module);
        _store = new IndexedDbOutboxStore(JSInterop.JSRuntime);
    }

    private static T Callback<T>(JSRuntimeInvocation invocation)
        where T : class =>
        Assert.IsType<DotNetObjectReference<T>>(invocation.Arguments[0]).Value;

    [Fact]
    public async Task A_change_gives_the_latest_text_to_the_change_and_returns_what_the_script_then_holds()
    {
        var change = _module.Setup<string?>("change", _ => true);

        var changing = _store.ChangeAsync(latest => latest + " and more");
        var changer = Callback<IndexedDbOutboxStore.Changer>(change.Invocations.Single());
        Assert.Equal("queue and more", changer.Change("queue")); // what the script writes, under the lock
        change.SetResult("queue and more");

        Assert.Equal("queue and more", await changing);
    }

    [Fact]
    public async Task A_change_the_browser_cant_keep_is_an_io_failure()
    {
        _module.Setup<string?>("change", _ => true).SetException(new JSException("QuotaExceededError"));

        var failure = await Assert.ThrowsAsync<IOException>(() => _store.ChangeAsync(_ => "queue"));

        Assert.IsType<JSException>(failure.InnerException);
    }

    [Fact]
    public async Task A_script_that_doesnt_load_is_an_io_failure_and_is_tried_again_next_time()
    {
        var browser = new NoScripts();
        await using var store = new IndexedDbOutboxStore(browser);

        await Assert.ThrowsAsync<IOException>(() => store.ChangeAsync(_ => null));
        await Assert.ThrowsAsync<IOException>(() => store.ChangeAsync(_ => null));

        Assert.Equal(2, browser.Imports);
    }

    [Fact]
    public async Task Closing_while_the_script_loads_and_then_fails_is_fine()
    {
        var browser = new SlowScripts();
        var store = new IndexedDbOutboxStore(browser);
        var changing = store.ChangeAsync(_ => null);
        var closing = store.DisposeAsync().AsTask();

        browser.Loading.SetException(new JSException("Failed to fetch dynamically imported module"));

        await Assert.ThrowsAsync<IOException>(() => changing);
        await closing; // doesn't throw
    }

    // A browser whose script loads when the test says.
    private sealed class SlowScripts : IJSRuntime
    {
        public TaskCompletionSource<IJSObjectReference> Loading { get; } = new();

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => (TValue)await Loading.Task;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    // A browser where the script can't be fetched.
    private sealed class NoScripts : IJSRuntime
    {
        public int Imports { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Imports++;
            return ValueTask.FromException<TValue>(new JSException("Failed to fetch dynamically imported module"));
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    [Fact]
    public async Task The_script_is_loaded_once()
    {
        _module.Setup<string?>("change", _ => true).SetResult(null);

        await _store.ChangeAsync(_ => null);
        await _store.ChangeAsync(_ => null);

        Assert.Equal(1, Calls("import"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // another tab holds the turn: not run
    public async Task A_send_runs_when_the_script_hands_it_the_turn(bool turn)
    {
        var trySend = _module.Setup<bool>("trySendTurn", _ => true);
        var sent = 0;

        var sending = _store.TrySendTurnAsync(() =>
        {
            sent++;
            return Task.CompletedTask;
        });
        if (turn)
        {
            await Callback<IndexedDbOutboxStore.Sender>(trySend.Invocations.Single()).Send();
        }

        trySend.SetResult(turn);

        Assert.Equal(turn, await sending);
        Assert.Equal(turn ? 1 : 0, sent);
    }

    [Fact]
    public async Task A_send_that_fails_fails_as_it_did_not_as_the_script_passed_it_on()
    {
        var trySend = _module.Setup<bool>("trySendTurn", _ => true);

        var sending = _store.TrySendTurnAsync(() => throw new InvalidOperationException("A bug"));
        var sender = Callback<IndexedDbOutboxStore.Sender>(trySend.Invocations.Single());
        await Assert.ThrowsAsync<InvalidOperationException>(sender.Send);
        trySend.SetException(new JSException("A bug")); // the script rejects with it

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => sending);
        Assert.Equal("A bug", failure.Message);
    }

    [Fact]
    public async Task A_turn_the_browser_cant_hold_is_an_io_failure()
    {
        _module.Setup<bool>("trySendTurn", _ => true).SetException(new JSException("Web Locks unavailable"));

        await Assert.ThrowsAsync<IOException>(() => _store.TrySendTurnAsync(() => Task.CompletedTask));
    }

    [Fact]
    public async Task Closing_works_before_the_script_is_loaded_and_after()
    {
        await new IndexedDbOutboxStore(JSInterop.JSRuntime).DisposeAsync(); // never loaded
        _module.Setup<string?>("change", _ => true).SetResult(null);
        await _store.ChangeAsync(_ => null);

        await _store.DisposeAsync();

        Assert.Equal(1, Calls("import"));
    }
}
