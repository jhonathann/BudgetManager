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

        var forgetAll = _module.SetupVoid("forgetAll", _ => true);
        forgetAll.SetVoidResult();

        Assert.Equal("{}", await _memory.RecallAsync("member"));
        await _memory.RememberAsync("member", null); // forgets
        await _memory.ForgetAllAsync();

        Assert.Equal(["member", null], remember.Invocations.Single().Arguments);
        Assert.Single(forgetAll.Invocations);
        Assert.Equal(1, Calls("import"));
    }

    public static TheoryData<Exception> Failures() =>
    [
        new JSException("SecurityError: storage is disabled"),
        new JSDisconnectedException("The page is gone."),
        new TaskCanceledException(),
    ];

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Storage_or_a_page_that_fails_is_nothing_remembered(Exception failure)
    {
        _module.Setup<string?>("recall", _ => true).SetException(failure);
        _module.SetupVoid("remember", _ => true).SetException(failure);
        _module.SetupVoid("forgetAll", _ => true).SetException(failure);

        Assert.Null(await _memory.RecallAsync("member"));
        await _memory.RememberAsync("member", "{}"); // doesn't throw: lost
        await _memory.ForgetAllAsync();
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
    public async Task Closing_works_before_the_script_is_loaded_and_after()
    {
        await new BrowserMemory(JSInterop.JSRuntime).DisposeAsync(); // never loaded
        _module.Setup<string?>("recall", _ => true).SetResult(null);
        await _memory.RecallAsync("member");

        await _memory.DisposeAsync();

        Assert.Equal(1, Calls("import"));
    }
}
