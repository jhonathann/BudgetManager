using BudgetManager.Ui.Shell;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>One of the app's scripts: imported once, a failed import tried again, closing tolerant of one that never loaded.</summary>
public sealed class ScriptModuleTests : UiTestContext
{
    private const string Path = "./_content/BudgetManager.Ui/some.js";

    [Fact]
    public async Task It_is_imported_once_by_whichever_call_comes_first()
    {
        var module = new ScriptModule(JSInterop.JSRuntime, Path);
        JSInterop.SetupModule(Path);

        var (first, second) = (module.GetAsync(), module.GetAsync());

        Assert.Same(await first, await second);
        Assert.Equal(1, Calls("import"));
    }

    [Fact]
    public async Task A_failed_import_fails_and_the_next_call_tries_again()
    {
        var browser = new NoScripts();
        var module = new ScriptModule(browser, Path);

        await Assert.ThrowsAsync<JSException>(module.GetAsync);
        await Assert.ThrowsAsync<JSException>(module.GetAsync);

        Assert.Equal(2, browser.Imports);
    }

    [Fact]
    public async Task Closing_works_before_it_is_loaded_and_after()
    {
        await new ScriptModule(JSInterop.JSRuntime, Path).DisposeAsync(); // never loaded
        JSInterop.SetupModule(Path);
        var module = new ScriptModule(JSInterop.JSRuntime, Path);
        await module.GetAsync();

        await module.DisposeAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Closing_while_it_loads_waits_and_tolerates_a_failed_load(bool loads)
    {
        var browser = new SlowScripts();
        var module = new ScriptModule(browser, Path);
        var loading = module.GetAsync();
        var closing = module.DisposeAsync().AsTask();

        if (loads)
        {
            JSInterop.SetupModule(Path);
            browser.Loading.SetResult(await JSInterop.JSRuntime.InvokeAsync<IJSObjectReference>("import", Path));
            await loading;
        }
        else
        {
            browser.Loading.SetException(new JSException("Failed to fetch dynamically imported module"));
            await Assert.ThrowsAsync<JSException>(() => loading);
        }

        await closing; // doesn't throw
    }
}
