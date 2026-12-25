using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D29: screens reload when the app comes back to the front (focus.js tells AppFocus).</summary>
public class AppFocusTests : UiTestContext
{
    private AppFocus Focus => Services.GetRequiredService<AppFocus>();

    [Fact]
    public async Task If_the_script_cant_run_the_app_carries_on()
    {
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetException(new Microsoft.JSInterop.JSException("blocked"));

        await Focus.WatchAsync(); // no error: screens still load on open and with "Actualizar"

        Assert.Equal(1, Calls("watch"));
    }

    [Fact]
    public void The_app_starts_watching_once_when_it_starts()
    {
        Api.Answer("api/me", Member);
        var module = JSInterop.SetupModule(AppFocus.Module);
        var watch = module.SetupVoid("watch", _ => true);
        watch.SetVoidResult();

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Single(watch.Invocations)); // focus.js's own (connection.js has a watch too)
    }

    [Fact]
    public void Returning_tells_every_screen_listening()
    {
        var heard = 0;
        Focus.Returned += () => heard++;
        Focus.Returned += () => heard++;

        Focus.OnReturned();

        Assert.Equal(2, heard);
    }

    [Fact]
    public void Returning_with_nobody_listening_is_fine() => Focus.OnReturned();

    [Fact]
    public async Task Closing_the_app_stops_watching()
    {
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        module.SetupVoid("unwatch", _ => true).SetVoidResult();
        var focus = new AppFocus(JSInterop.JSRuntime);
        await focus.WatchAsync();

        await focus.DisposeAsync();

        Assert.Equal(1, Calls("unwatch"));
    }

    [Fact]
    public async Task Closing_waits_for_the_script_to_stop_watching()
    {
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        var unwatch = module.SetupVoid("unwatch", _ => true);
        var watcher = new AppFocus(JSInterop.JSRuntime);
        await watcher.WatchAsync();

        var closing = watcher.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        unwatch.SetVoidResult();

        await closing;
    }

    [Fact]
    public async Task Closing_after_the_page_is_gone_is_fine()
    {
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        module.SetupVoid("unwatch", _ => true).SetException(new Microsoft.JSInterop.JSDisconnectedException("The WebView is gone."));
        var watcher = new AppFocus(JSInterop.JSRuntime);
        await watcher.WatchAsync();

        await watcher.DisposeAsync(); // doesn't throw
    }

    [Fact]
    public async Task Closing_before_watching_does_nothing()
    {
        await new AppFocus(JSInterop.JSRuntime).DisposeAsync();

        Assert.Equal(0, Calls("unwatch"));
    }
}
