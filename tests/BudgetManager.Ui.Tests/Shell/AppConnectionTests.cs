using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D6: what was kept offline is sent when the connection comes back (connection.js tells AppConnection).</summary>
public class AppConnectionTests : UiTestContext
{
    private AppConnection Connection => Services.GetRequiredService<AppConnection>();

    [Fact]
    public async Task If_the_script_cant_run_the_app_carries_on()
    {
        var module = JSInterop.SetupModule(AppConnection.Module);
        var watch = module.SetupVoid("watch", _ => true);
        watch.SetException(new Microsoft.JSInterop.JSException("blocked"));

        await Connection.WatchAsync(); // no error: what is kept still goes on its waits and when the app returns

        Assert.Single(watch.Invocations);
    }

    [Fact]
    public void The_app_starts_watching_once_when_it_starts()
    {
        var module = JSInterop.SetupModule(AppConnection.Module);
        var watch = module.SetupVoid("watch", _ => true);
        watch.SetVoidResult();

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Single(watch.Invocations));
    }

    [Fact]
    public void Coming_back_tells_everyone_listening()
    {
        var heard = 0;
        Connection.Back += () => heard++;
        Connection.Back += () => heard++;

        Connection.OnBack();

        Assert.Equal(2, heard);
    }

    [Fact]
    public void Coming_back_with_nobody_listening_is_fine() => Connection.OnBack();

    [Fact]
    public void It_says_it_settled_once_after_the_last_time_the_connection_came_back()
    {
        var settled = 0;
        Connection.Settled += () => settled++;

        Connection.OnBack();
        Clock.Advance(TimeSpan.FromSeconds(1));
        Connection.OnBack(); // the network flapping: counted from the last
        Clock.Advance(AppConnection.Settle - TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, settled);
        Clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(1, settled);
    }

    [Fact]
    public async Task Closed_it_says_nothing_more()
    {
        var connection = new AppConnection(JSInterop.JSRuntime, Clock);
        var settled = 0;
        connection.Settled += () => settled++;
        connection.OnBack();

        await connection.DisposeAsync();
        Clock.Advance(AppConnection.Settle);

        Assert.Equal(0, settled);
    }

    [Fact]
    public async Task Closing_the_app_stops_watching()
    {
        var module = JSInterop.SetupModule(AppConnection.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        var unwatch = module.SetupVoid("unwatch", _ => true);
        unwatch.SetVoidResult();
        var connection = new AppConnection(JSInterop.JSRuntime, Clock);
        await connection.WatchAsync();

        await connection.DisposeAsync();

        Assert.Single(unwatch.Invocations);
    }

    [Fact]
    public async Task Closing_waits_for_the_script_to_stop_watching()
    {
        var module = JSInterop.SetupModule(AppConnection.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        var unwatch = module.SetupVoid("unwatch", _ => true);
        var watcher = new AppConnection(JSInterop.JSRuntime, Clock);
        await watcher.WatchAsync();

        var closing = watcher.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        unwatch.SetVoidResult();

        await closing;
    }

    [Fact]
    public async Task Closing_after_the_page_is_gone_is_fine()
    {
        var module = JSInterop.SetupModule(AppConnection.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        module.SetupVoid("unwatch", _ => true).SetException(new Microsoft.JSInterop.JSDisconnectedException("The WebView is gone."));
        var watcher = new AppConnection(JSInterop.JSRuntime, Clock);
        await watcher.WatchAsync();

        await watcher.DisposeAsync(); // doesn't throw
    }

    [Fact]
    public async Task Closing_before_watching_does_nothing()
    {
        await new AppConnection(JSInterop.JSRuntime, Clock).DisposeAsync();

        Assert.Equal(0, Calls("unwatch"));
    }
}
