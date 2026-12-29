using BudgetManager.Domain.Accounts;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// «Patrimonio · Resumen» in a real browser (D35, #179): budget.css puts net worth beside «En qué está» and the kinds in
/// two columns on wide screens, and under 860px stacks them, each table within the screen (an admin's actions column
/// too), which bUnit (no CSS) can't see. Made-up accounts (D12), each with a record last month and this month.
/// </summary>
public sealed class PatrimonioLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    [BrowserFact]
    public async Task A_wide_screen_has_net_worth_beside_what_it_is_made_of_and_the_kinds_in_two_columns()
    {
        var tab = await OpenWithAccountsAsync(1280, 900);

        var hero = (await tab.Locator(".wealth-hero").BoundingBoxAsync())!;
        var composition = (await tab.Locator(".wealth-composition").BoundingBoxAsync())!;
        Assert.True(composition.X > hero.X + hero.Width - 1 && Math.Abs(composition.Y - hero.Y) < 1); // side by side
        var kinds = await tab.Locator(".wealth-section").AllAsync();
        Assert.True((await kinds[1].BoundingBoxAsync())!.X > (await kinds[0].BoundingBoxAsync())!.X); // two columns

        await tab.Locator(".networth-hit").Last.HoverAsync();
        await Expect(tab.Locator(".networth-tip")).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task The_chart_s_slider_moves_month_by_month_with_the_keys_without_scrolling_the_page()
    {
        var tab = await OpenWithAccountsAsync(1280, 900);
        var months = await tab.Locator(".networth-point").CountAsync();
        var scrolled = await tab.EvaluateAsync<double>("() => window.scrollY");

        await tab.Locator(".networth-slider").FocusAsync();
        await Expect(tab.Locator(".networth-tip")).ToBeVisibleAsync(); // the latest month
        await tab.Keyboard.PressAsync("Home");
        await Expect(tab.Locator(".networth-point").First).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("shown"));
        await tab.Keyboard.PressAsync("ArrowRight");
        await Expect(tab.Locator(".networth-point").Nth(Math.Min(1, months - 1))).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("shown"));

        Assert.Equal(scrolled, await tab.EvaluateAsync<double>("() => window.scrollY")); // Home didn't scroll the page
        await tab.Keyboard.PressAsync("Tab"); // and Tab still leaves
        await Expect(tab.Locator(".networth-tip")).ToHaveCountAsync(0);
    }

    [BrowserFact]
    public async Task A_phone_stacks_everything_within_the_screen_with_room_to_tap()
    {
        var tab = await OpenWithAccountsAsync(390, 844);

        var hero = (await tab.Locator(".wealth-hero").BoundingBoxAsync())!;
        Assert.True((await tab.Locator(".wealth-composition").BoundingBoxAsync())!.Y >= hero.Y + hero.Height); // under it
        var kinds = await tab.Locator(".wealth-section").AllAsync();
        Assert.True((await kinds[1].BoundingBoxAsync())!.Y > (await kinds[0].BoundingBoxAsync())!.Y); // one column
        Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")); // nothing spills sideways
        Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.wealth-section')].every(k => k.scrollWidth <= k.clientWidth)")); // each table within its card
        await Expect(tab.Locator(".wealth-owner").First).ToBeHiddenAsync(); // the owner shows under the name instead
        await Expect(tab.Locator(".wealth-owner-under").First).ToBeVisibleAsync();
        Assert.True((await tab.Locator(".wealth-group-toggle").BoundingBoxAsync())!.Height >= 44); // a finger's room
        var menu = (await tab.Locator(".account-menu button").First.BoundingBoxAsync())!; // an admin's actions, at the row's end
        Assert.True(menu.Height >= 44 && menu.X + menu.Width <= 390);
        Assert.True((await tab.Locator(".wealth-periods .mud-radio").First.BoundingBoxAsync())!.Height >= 32);

        await tab.Locator(".wealth-group-toggle").ClickAsync();
        await Expect(tab.Locator(".wealth-account")).ToHaveCountAsync(2);
    }

    private async Task<IPage> OpenWithAccountsAsync(int width, int height)
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(width, height);
        await AccountsAsync();
        await tab.GotoAsync("/wealth");
        await Expect(tab.Locator(".wealth-hero")).ToBeVisibleAsync();
        return tab;
    }

    // A bank account, two portfolios at one provider, a pension, a flat and a loan, each noted last month and today.
    private async Task AccountsAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var accounts = services.GetRequiredService<WealthAccounts>();
        var entries = services.GetRequiredService<AccountEntries>();
        await using var db = App.Db();
        var ana = (await db.Members.SingleAsync(Ct)).Id;
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)); // the family's date
        var lastMonth = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
        foreach (var (name, kind, institution, value) in new (string, AccountKind, string?, decimal)[]
                 {
                     ("Cuenta de ahorros", AccountKind.Bank, null, 9_200_000m),
                     ("Conservador", AccountKind.Investment, "Fondora", 14_100_000m),
                     ("Moderado", AccountKind.Investment, "Fondora", 21_700_000m),
                     ("Pensión voluntaria", AccountKind.Pension, null, 21_000_000m),
                     ("Apartamento", AccountKind.Asset, null, 230_000_000m),
                     ("Crédito del carro", AccountKind.Debt, null, 10_000_000m),
                 })
        {
            var account = await accounts.AddAsync(new(name, kind, institution, null, false, null), Ct);
            await entries.AddAsync(Guid.CreateVersion7(), account.Id, new(lastMonth, value - 500_000m, 0m), ana, Ct);
            await entries.AddAsync(Guid.CreateVersion7(), account.Id, new(today, value, 0m), ana, Ct);
        }
    }
}
