using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D29: screens reload when the app comes back to the front (focus.js tells AppFocus).</summary>
public class AppFocusTests : UiTestContext
{
    private AppFocus Focus => Services.GetRequiredService<AppFocus>();

    [Fact]
    public async Task Watching_starts_once_however_many_screens_ask()
    {
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();

        await Focus.WatchAsync();
        await Focus.WatchAsync();

        Assert.Equal(1, Calls("watch"));
    }

    [Fact]
    public async Task If_the_script_cant_run_the_app_carries_on_and_tries_again_next_time()
    {
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetException(new Microsoft.JSInterop.JSException("blocked"));

        await Focus.WatchAsync();
        await Focus.WatchAsync();

        Assert.Equal(2, Calls("watch")); // not marked as watching after a failure
    }

    [Fact]
    public void The_app_starts_watching_once_the_device_is_signed_in()
    {
        Api.Answer("api/me", Member);
        var module = JSInterop.SetupModule(AppFocus.Module);
        module.SetupVoid("watch", _ => true).SetVoidResult();

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal(1, Calls("watch")));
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
    public async Task Closing_before_watching_does_nothing()
    {
        await new AppFocus(JSInterop.JSRuntime).DisposeAsync();

        Assert.Equal(0, Calls("unwatch"));
    }
}
