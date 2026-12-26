using BudgetManager.Ui.Shell;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// A script that watches the page for one of the app's listeners (focus.js, connection.js, new-movement-key.js): loaded,
/// told to watch, told to stop on closing; closed while it loads, it never watches (its stopping could end a newer
/// watcher's); a script that can't load or watch, or a page already gone, isn't an error.
/// </summary>
public class WatchedScriptTests : UiTestContext
{
    private const string Path = "./_content/BudgetManager.Ui/watching.js";

    private sealed class Listener;

    private readonly Listener _listener = new();

    [Fact]
    public async Task It_loads_the_script_and_hands_it_the_listener()
    {
        var module = JSInterop.SetupModule(Path);
        await using var script = new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener);

        await script.WatchAsync();

        var watch = Assert.Single(module.Invocations["watch"]);
        Assert.Same(_listener, ((DotNetObjectReference<Listener>)watch.Arguments[0]!).Value);
    }

    [Fact]
    public async Task Closing_stops_the_watching_once()
    {
        var module = JSInterop.SetupModule(Path);
        var script = new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener);
        await script.WatchAsync();

        await script.DisposeAsync();
        await script.DisposeAsync();

        Assert.Single(module.Invocations["unwatch"]);
        var handed = (DotNetObjectReference<Listener>)module.Invocations["watch"].Single().Arguments[0]!;
        Assert.Throws<ObjectDisposedException>(() => handed.Value); // let go: the listener isn't kept for the page
    }

    [Fact]
    public async Task Closed_while_it_starts_watching_it_stops_after()
    {
        var module = JSInterop.SetupModule(Path);
        var watch = module.SetupVoid("watch", _ => true);
        var script = new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener);
        var watching = script.WatchAsync();

        var closing = script.DisposeAsync().AsTask();
        watch.SetVoidResult();
        await watching;
        await closing;

        Assert.Single(module.Invocations["unwatch"]); // sent after the watching, as the calls keep their order
    }

    [Fact]
    public async Task Closing_waits_for_the_script_to_stop_watching()
    {
        var module = JSInterop.SetupModule(Path);
        var unwatch = module.SetupVoid("unwatch");
        var script = new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener);
        await script.WatchAsync();

        var closing = script.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        unwatch.SetVoidResult();

        await closing;
    }

    [Fact]
    public async Task Closed_while_it_loads_it_never_watches()
    {
        var browser = new SlowScripts();
        var script = new WatchedScript<Listener>(browser, Path, _listener);
        var watching = script.WatchAsync();

        await script.DisposeAsync();
        var module = JSInterop.SetupModule(Path);
        browser.Loading.SetResult(await JSInterop.JSRuntime.InvokeAsync<IJSObjectReference>("import", Path));
        await watching;

        Assert.Empty(module.Invocations["watch"]);
        Assert.Empty(module.Invocations["unwatch"]); // a newer watcher's watching stays
    }

    [Fact]
    public async Task Closed_while_it_loads_after_the_page_is_gone_is_fine()
    {
        var browser = new SlowScripts();
        var script = new WatchedScript<Listener>(browser, Path, _listener);
        var watching = script.WatchAsync();
        await script.DisposeAsync();

        browser.Loading.SetResult(new GoneModule());

        await watching; // doesn't throw
    }

    [Fact]
    public async Task A_script_that_cant_load_or_watch_watches_nothing_and_closes()
    {
        var unloaded = new WatchedScript<Listener>(new NoScripts(), Path, _listener);
        JSInterop.SetupModule(Path).SetupVoid("watch", _ => true).SetException(new JSException("blocked"));
        var unwatched = new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener);

        await unloaded.WatchAsync(); // no error
        await unwatched.WatchAsync();
        await unloaded.DisposeAsync();
        await unwatched.DisposeAsync();

        Assert.Equal(1, Calls("unwatch")); // the loaded one's: its failed watching may have begun
    }

    [Fact]
    public async Task Closing_after_the_page_is_gone_is_fine()
    {
        JSInterop.SetupModule(Path).SetupVoid("unwatch").SetException(new JSDisconnectedException("The WebView is gone."));
        var script = new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener);
        await script.WatchAsync();

        await script.DisposeAsync(); // doesn't throw
    }

    [Fact]
    public async Task Closing_before_watching_does_nothing()
    {
        await new WatchedScript<Listener>(JSInterop.JSRuntime, Path, _listener).DisposeAsync();

        Assert.Equal(0, Calls("unwatch"));
    }

    /// <summary>A module whose page is gone: letting it go fails as a torn-down WebView does.</summary>
    private sealed class GoneModule : IJSObjectReference
    {
        public ValueTask DisposeAsync() => ValueTask.FromException(new JSDisconnectedException("The WebView is gone."));

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromException<TValue>(new JSDisconnectedException("The WebView is gone."));

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }
}
