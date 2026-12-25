using Microsoft.Playwright;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// What the device remembers between starts, in a real browser (D6, #110 part 3a): memory.js over localStorage, shared
/// by the site's tabs. What is remembered, and when, is DeviceSession's, tested with bUnit.
/// </summary>
public sealed class DeviceMemoryTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string Load = "async () => window.memory = await import('/_content/BudgetManager.Ui/memory.js')";

    private async Task<IPage> TabAsync()
    {
        var tab = await Context.NewPageAsync();
        await tab.GotoAsync(Bare);
        await tab.EvaluateAsync(Load);
        return tab;
    }

    [BrowserFact]
    public async Task It_remembers_across_tabs_under_its_own_prefix_and_forgets_when_told()
    {
        var first = await TabAsync();
        var second = await TabAsync();

        await first.EvaluateAsync("() => window.memory.remember('member', '{\"name\":\"Ana\"}')");
        var recalled = await second.EvaluateAsync<string?>("() => window.memory.recall('member')");
        var unprefixed = await second.EvaluateAsync<string?>("() => localStorage.getItem('member')");
        await second.EvaluateAsync("() => window.memory.remember('member', null)");

        Assert.Equal("{\"name\":\"Ana\"}", recalled);
        Assert.Null(unprefixed); // kept under the app's own prefix, apart from anything else on the site
        Assert.Null(await first.EvaluateAsync<string?>("() => window.memory.recall('member')"));
    }

    [BrowserFact]
    public async Task Forgetting_all_forgets_what_it_remembers_and_nothing_else_of_the_sites()
    {
        var tab = await TabAsync();
        await tab.EvaluateAsync("() => { window.memory.remember('member', 'a'); window.memory.remember('categories', 'b'); localStorage.setItem('other', 'c'); }");

        await tab.EvaluateAsync("() => window.memory.forgetAll()");

        Assert.Null(await tab.EvaluateAsync<string?>("() => window.memory.recall('member')"));
        Assert.Null(await tab.EvaluateAsync<string?>("() => window.memory.recall('categories')"));
        Assert.Equal("c", await tab.EvaluateAsync<string?>("() => localStorage.getItem('other')"));
    }
}
