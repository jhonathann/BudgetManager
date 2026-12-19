using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D29: "Actualizar" reloads when pressed and when the app comes back to the front.</summary>
public class RefreshButtonTests : UiTestContext
{
    [Fact]
    public async Task It_reloads_when_pressed_and_when_the_app_returns_until_it_is_gone()
    {
        var refreshes = 0;
        var button = Render<RefreshButton>(p => p.Add(b => b.OnRefresh, EventCallback.Factory.Create(this, () => refreshes++)));

        button.Find("button").Click();
        await button.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        button.WaitForAssertion(() => Assert.Equal(2, refreshes));
        await DisposeComponentsAsync();
        Services.GetRequiredService<AppFocus>().OnReturned();

        Assert.Equal(2, refreshes);
    }
}
