using BudgetManager.Ui.Movements;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// The Ctrl+Enter key's own part (#135): it starts listening once, when first drawn. What it does when pressed is in
/// <see cref="MovementsPageTests"/>; loading and closing its script, in WatchedScriptTests.
/// </summary>
public class NewMovementKeyTests : UiTestContext
{
    [Fact]
    public async Task Drawn_again_it_listens_once()
    {
        var script = JSInterop.SetupModule(NewMovementKey.Module);
        var key = Render<NewMovementKey>();
        await WaitForAsync(() => script.Invocations["watch"].Count == 1);

        key.Render();

        Assert.Single(script.Invocations["watch"]);
    }

    [Fact]
    public async Task Closed_it_stops_listening()
    {
        var script = JSInterop.SetupModule(NewMovementKey.Module);
        var key = Render<NewMovementKey>();
        await WaitForAsync(() => script.Invocations["watch"].Count == 1);

        await key.Instance.DisposeAsync();

        Assert.Single(script.Invocations["unwatch"]);
    }

    [Fact]
    public async Task Closed_before_it_was_drawn_it_lets_nothing_go() =>
        await new NewMovementKey().DisposeAsync(); // no script to close
}
