using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// Ctrl+Enter on a computer (#135, shortcut.js hears it: the browser tests): «Nuevo movimiento» as the + button opens
/// it, never over an open dialog, and nothing heard once the signed-in frame is gone. The buttons show the key.
/// </summary>
public partial class MovementsPageTests
{
    private BunitJSModuleInterop KeyScript() => JSInterop.SetupModule(NewMovementKey.Module);

    private static NewMovementKey Heard(BunitJSModuleInterop script, IRenderedComponent<Routes> page)
    {
        page.WaitForAssertion(() => Assert.Single(script.Invocations["watch"]));
        return ((DotNetObjectReference<NewMovementKey>)script.Invocations["watch"].Single().Arguments[0]!).Value;
    }

    [Fact]
    public async Task Ctrl_Enter_opens_the_form_from_any_screen()
    {
        var script = KeyScript();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/budget");
        var page = Render<Routes>();

        await Heard(script, page).OnPressed();

        FormOpens(page);
        Assert.Contains("/movements", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ctrl_Enter_with_a_dialog_open_leaves_it_alone()
    {
        var script = KeyScript();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movements");
        var page = Render<Routes>();
        var key = Heard(script, page);
        page.WaitForAssertion(() => page.Find(".add-movement:not([disabled])"));
        page.Find(".add-movement").Click();
        FormOpens(page);

        await key.OnPressed();

        Assert.Single(page.FindAll(".mud-dialog"));
        Assert.False(Services.GetRequiredService<NewMovementShortcut>().Waiting); // not asked: nothing opens it later
    }

    [Fact]
    public void The_buttons_that_open_the_form_show_the_key()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/movements");
        var page = Render<Routes>();
        page.WaitForAssertion(() => ShowsTheKey(page.Find(".add-movement")));

        navigation.NavigateTo("/");

        page.WaitForAssertion(() => ShowsTheKey(page.Find(".new-movement")));
    }

    private static void ShowsTheKey(AngleSharp.Dom.IElement button)
    {
        Assert.Equal("Nuevo movimiento (Ctrl+Enter)", button.GetAttribute("title"));
        Assert.Equal("Control+Enter", button.GetAttribute("aria-keyshortcuts"));
    }

    [Fact]
    public async Task Once_the_frame_is_gone_the_key_is_no_longer_heard()
    {
        var script = KeyScript();
        var page = Render<Routes>();
        var key = Heard(script, page);

        await DisposeComponentsAsync();
        await key.OnPressed(); // a press already on its way

        Assert.Single(script.Invocations["unwatch"]);
        Assert.False(Services.GetRequiredService<NewMovementShortcut>().Waiting);
    }

    [Fact]
    public async Task Gone_while_the_script_loads_it_stops_listening_once_loaded()
    {
        var script = KeyScript();
        var watching = script.SetupVoid("watch", _ => true);
        var key = Render<NewMovementKey>();

        await key.Instance.DisposeAsync(); // the frame gone before the script answered
        watching.SetVoidResult();

        await WaitForAsync(() => script.Invocations["unwatch"].Count == 1);
    }

    [Fact]
    public async Task Drawn_again_it_listens_once()
    {
        var script = KeyScript();
        var key = Render<NewMovementKey>();
        await WaitForAsync(() => script.Invocations["watch"].Count == 1);

        key.Render();

        Assert.Single(script.Invocations["watch"]);
    }

    [Fact]
    public void Without_the_script_the_screens_still_work()
    {
        KeyScript().SetupVoid("watch", _ => true).SetException(new JSException("blocked"));

        var key = Render<NewMovementKey>(); // a failure here would be the screens' error

        Assert.Empty(key.Markup);
    }

    [Fact]
    public async Task A_page_already_gone_doesnt_fail_closing_the_frame()
    {
        var script = KeyScript();
        script.SetupVoid("unwatch").SetException(new JSDisconnectedException("The web view is gone."));
        var key = Render<NewMovementKey>();
        await WaitForAsync(() => script.Invocations["watch"].Count == 1);

        await key.Instance.DisposeAsync(); // no exception

        Assert.Single(script.Invocations["unwatch"]);
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        Assert.True(done());
    }
}
