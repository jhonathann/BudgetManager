using BudgetManager.Ui.Shell;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// The web app's device memory (D6, #110): what it asks of memory.js, and that the script's failures are nothing
/// remembered, never an error. The script itself runs in the browser tests (D31).
/// </summary>
public sealed class BrowserMemoryTests : UiTestContext
{
    private readonly BunitJSModuleInterop _module;
    private readonly BrowserMemory _memory;

    public BrowserMemoryTests()
    {
        _module = JSInterop.SetupModule(BrowserMemory.Module);
        _memory = new BrowserMemory(JSInterop.JSRuntime);
    }

    [Fact]
    public async Task It_recalls_and_remembers_through_the_script_loaded_once()
    {
        _module.Setup<string?>("recall", i => Equals(i.Arguments[0], "member")).SetResult("{}");
        var remember = _module.SetupVoid("remember", _ => true);
        remember.SetVoidResult();

        Assert.Equal("{}", await _memory.RecallAsync("member"));
        await _memory.RememberAsync("member", null); // forgets

        Assert.Equal(["member", null], remember.Invocations.Single().Arguments);
        Assert.Equal(1, Calls("import"));
    }

    [Fact]
    public async Task Storage_that_fails_is_nothing_remembered()
    {
        _module.Setup<string?>("recall", _ => true).SetException(new JSException("SecurityError: storage is disabled"));
        _module.SetupVoid("remember", _ => true).SetException(new JSException("QuotaExceededError"));

        Assert.Null(await _memory.RecallAsync("member"));
        await _memory.RememberAsync("member", "{}"); // doesn't throw: lost
    }

    [Fact]
    public async Task A_script_that_doesnt_load_is_nothing_remembered_and_is_tried_again_next_time()
    {
        var browser = new NoScripts();
        await using var memory = new BrowserMemory(browser);

        Assert.Null(await memory.RecallAsync("member"));
        await memory.RememberAsync("member", "{}");

        Assert.Equal(2, browser.Imports);
        await memory.DisposeAsync(); // never loaded: nothing to let go
    }

    [Fact]
    public async Task Closing_while_the_script_loads_and_then_fails_is_fine()
    {
        var browser = new SlowScripts();
        var memory = new BrowserMemory(browser);
        var recalling = memory.RecallAsync("member");
        var closing = memory.DisposeAsync().AsTask();

        browser.Loading.SetException(new JSException("Failed to fetch dynamically imported module"));

        Assert.Null(await recalling);
        await closing; // doesn't throw
    }

    [Fact]
    public async Task Closing_works_before_the_script_is_loaded_and_after()
    {
        await new BrowserMemory(JSInterop.JSRuntime).DisposeAsync(); // never loaded
        _module.Setup<string?>("recall", _ => true).SetResult(null);
        await _memory.RecallAsync("member");

        await _memory.DisposeAsync();

        Assert.Equal(1, Calls("import"));
    }

    [Fact]
    public void The_browser_remembers_unless_an_app_says_where_before_or_after_the_screens()
    {
        var site = new Uri("https://budget.example/");
        var before = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddAppMemory<FakeDeviceMemory>().AddBudgetUi(site);
        var after = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddBudgetUi(site).AddAppMemory<FakeDeviceMemory>();
        var none = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddBudgetUi(site);

        Assert.Equal(typeof(FakeDeviceMemory), Assert.Single(before, s => s.ServiceType == typeof(IDeviceMemory)).ImplementationType);
        Assert.Equal(typeof(FakeDeviceMemory), Assert.Single(after, s => s.ServiceType == typeof(IDeviceMemory)).ImplementationType);
        Assert.Equal(typeof(BrowserMemory), Assert.Single(none, s => s.ServiceType == typeof(IDeviceMemory)).ImplementationType);
    }
}
