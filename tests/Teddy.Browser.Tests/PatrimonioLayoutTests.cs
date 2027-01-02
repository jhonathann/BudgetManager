using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Teddy.Domain.Accounts;
using Teddy.Domain.Refusals;
using Teddy.Infrastructure.Wealth;
using static Microsoft.Playwright.Assertions;

namespace Teddy.Browser.Tests;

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
        var columns = await tab.Locator(".wealth-column").AllAsync();
        Assert.True((await columns[1].BoundingBoxAsync())!.X > (await columns[0].BoundingBoxAsync())!.X); // side by side too

        await tab.Locator(".line-chart-hit").Last.HoverAsync();
        await Expect(tab.Locator(".line-chart-tip")).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task Opening_a_provider_moves_only_the_cards_of_its_column()
    {
        var tab = await OpenWithAccountsAsync(1280, 900); // Disponible and Pensiones on the left, Inversiones and Bienes on the right
        var (pensions, assets) = (await TopAsync(tab, "pensions"), await TopAsync(tab, "assets"));

        await tab.Locator(".wealth-group-toggle").ClickAsync(); // Fondora, in Inversiones
        await Expect(tab.Locator(".wealth-account")).ToHaveCountAsync(2);

        Assert.Equal(pensions, await TopAsync(tab, "pensions"));
        Assert.True(await TopAsync(tab, "assets") > assets + 40);
    }

    [BrowserFact]
    public async Task A_small_window_s_month_names_have_room_beside_the_axis()
    {
        var tab = await OpenWithAccountsAsync(870, 900); // the narrowest with the sidebar and two columns

        await AssertMonthsApartAsync(tab);
    }

    private static async Task AssertMonthsApartAsync(IPage tab)
    {
        var months = await tab.EvaluateAsync<double[][]>(
            "() => [...document.querySelectorAll('.line-chart-months span')].map(m => m.getBoundingClientRect()).filter(r => r.width > 0).map(r => [r.left, r.right])");
        Assert.True(months.Length > 1);
        Assert.All(months.Zip(months.Skip(1)), pair => Assert.True(pair.First[1] + 4 <= pair.Second[0], "two months run together"));
        await Expect(tab.Locator(".line-chart-months span").Last).ToBeVisibleAsync(); // the latest always has its name
    }

    private static async Task<double> TopAsync(IPage tab, string kind) =>
        (await tab.Locator($"[aria-labelledby=wealth-section-{kind}]").BoundingBoxAsync())!.Y;

    [BrowserFact]
    public async Task On_a_phone_the_kinds_follow_their_order_the_axis_can_be_read_and_the_icons_are_centered()
    {
        var tab = await OpenWithAccountsAsync(390, 844);

        var tops = new List<double>();
        foreach (var kind in new[] { "available", "investments", "pensions", "assets", "debts" })
        {
            tops.Add(await TopAsync(tab, kind));
        }

        Assert.Equal(tops.Order(), tops);
        var ticks = await tab.EvaluateAsync<double[][]>(
            "() => [...document.querySelectorAll('.line-chart-tick')].map(t => t.getBoundingClientRect()).map(r => [r.left, r.top, r.right, r.bottom])");
        var hero = (await tab.Locator(".wealth-hero").BoundingBoxAsync())!;
        Assert.InRange(ticks.Length, 2, 6);
        Assert.True((await tab.Locator(".line-chart-drawing").BoundingBoxAsync())!.Height >= 6 * 28, "too low for six figures");
        Assert.All(ticks, t => Assert.True(t[0] >= hero.X, "a figure spills out of the card"));
        Assert.All(ticks.Zip(ticks.Skip(1)), pair => Assert.True(pair.Second[3] <= pair.First[1], "two figures overlap")); // from the bottom up
        await AssertMonthsApartAsync(tab);
        foreach (var month in new[] { 0, 3, 6, 11 }) // the box over it stays within the chart
        {
            await tab.Locator(".line-chart-hit").Nth(month).HoverAsync();
            var (tip, chart) = ((await tab.Locator(".line-chart-tip").BoundingBoxAsync())!, (await tab.Locator(".line-chart").BoundingBoxAsync())!);
            Assert.True(tip.X >= chart.X - 1 && tip.X + tip.Width <= chart.X + chart.Width + 1, $"month {month}: {tip.X} to {tip.X + tip.Width}");
            Assert.True(tip.Height <= 80, $"month {month}: squeezed, {tip.Height}px high"); // its three lines
        }

        foreach (var button in new[] { ".wealth-update-balances", ".wealth-add-account" })
        {
            await AssertIconCenteredAsync(tab.Locator(button));
        }
    }

    [BrowserFact]
    public async Task The_chart_s_slider_moves_month_by_month_with_the_keys_without_scrolling_the_page()
    {
        var tab = await OpenWithAccountsAsync(1280, 900);
        var months = await tab.Locator(".line-chart-point").CountAsync();
        var scrolled = await tab.EvaluateAsync<double>("() => window.scrollY");

        await tab.Locator(".line-chart-slider").FocusAsync();
        await Expect(tab.Locator(".line-chart-tip")).ToBeVisibleAsync(); // the latest month
        await tab.Keyboard.PressAsync("Home");
        await Expect(tab.Locator(".line-chart-point").First).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("shown"));
        await tab.Keyboard.PressAsync("ArrowRight");
        await Expect(tab.Locator(".line-chart-point").Nth(Math.Min(1, months - 1))).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("shown"));

        Assert.Equal(scrolled, await tab.EvaluateAsync<double>("() => window.scrollY")); // Home didn't scroll the page
        await tab.Keyboard.PressAsync("Tab"); // and Tab still leaves
        await Expect(tab.Locator(".line-chart-tip")).ToHaveCountAsync(0);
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

    [BrowserFact]
    public async Task On_a_phone_inversiones_keeps_each_table_within_its_card()
    {
        var tab = await OpenWithAccountsAsync(390, 844, "/wealth/investments");

        await Expect(tab.Locator(".investments-group")).ToHaveCountAsync(2); // Fondora, and the pension without an institution
        Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.investments-group')].every(k => k.scrollWidth <= k.clientWidth)"));
        await Expect(tab.Locator(".investments-putin").First).ToBeHiddenAsync(); // what was put in gives way; the group's line still says it
        await Expect(tab.Locator(".line-chart-line.line-chart-reference")).ToHaveCountAsync(1); // nearly flat: maybe no height to be "visible"
    }

    [BrowserFact]
    public async Task The_arrows_move_between_the_tabs_and_the_address_follows()
    {
        var tab = await OpenWithAccountsAsync(1280, 900);

        await tab.Locator("#wealth-tab-summary").FocusAsync();
        await tab.Keyboard.PressAsync("ArrowRight");

        await Expect(tab.Locator("#wealth-tab-investments")).ToBeFocusedAsync();
        await Expect(tab.Locator(".investments-hero")).ToBeVisibleAsync();
        Assert.EndsWith("/wealth/investments", tab.Url, StringComparison.Ordinal);
        Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.investments-group')].every(k => k.scrollWidth <= k.clientWidth)")); // six columns: each group the width
        await tab.GoBackAsync();
        await Expect(tab.Locator("#wealth-tab-summary")).ToHaveAttributeAsync("aria-selected", "true");
    }

    [BrowserFact]
    public async Task An_account_s_page_opens_from_its_row_and_fits_a_phone()
    {
        var tab = await OpenWithAccountsAsync(390, 844, "/wealth/investments");

        await tab.Locator(".wealth-account-link", new() { HasText = "Pensión voluntaria" }).ClickAsync();

        await Expect(tab.Locator("h1")).ToHaveTextAsync("Pensión voluntaria");
        await Expect(tab.Locator(".account-records-table tbody tr")).ToHaveCountAsync(2);
        Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.account-records')].every(k => k.scrollWidth <= k.clientWidth)"));
        await Expect(tab.Locator(".account-before").First).ToBeHiddenAsync(); // the value before gives way; the value after stays
        Assert.Equal(1, await tab.EvaluateAsync<int>("() => new Set([...document.querySelectorAll('.investments-rates dd')].map(d => d.getBoundingClientRect().y)).size")); // the three XIRRs on one line
        await Expect(tab.Locator(".account-contribution").First).ToBeHiddenAsync(); // the contribution goes under the value
        await Expect(tab.Locator(".account-contribution-under").First).ToBeVisibleAsync();
        await Expect(tab.Locator(".account-xirr").First).ToBeHiddenAsync(); // and the XIRR, to each record's change
        await Expect(tab.Locator(".account-change-share")).ToBeVisibleAsync(); // the second record's: the first has none
        Assert.True((await tab.Locator(".account-back").BoundingBoxAsync())!.Height >= 44);
        foreach (var width in (int[])[360, 390, 860, 1024, 1093, 1200]) // whatever the window, the records stay in their card
        {
            await tab.SetViewportSizeAsync(width, 844);
            Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), $"The page scrolls sideways at {width}.");
            var spills = await tab.EvaluateAsync<int>("() => { const k = document.querySelector('.account-records-scroll'); return k.scrollWidth - k.clientWidth; }");
            Assert.True(spills == 0 || width is 860 or 1024, $"The table is {spills} px wider than its card at {width}."); // there it may scroll, inside its card
        }

        await tab.SetViewportSizeAsync(390, 844);
        await tab.Locator(".account-back").ClickAsync();
        await Expect(tab.Locator("#wealth-tab-investments")).ToHaveAttributeAsync("aria-selected", "true"); // a followed account goes back to «Inversiones»
    }

    [BrowserFact]
    public async Task The_volatility_goes_under_its_xirr_and_leaves_the_rates_on_one_line_and_the_list_in_its_card()
    {
        var tab = await PairAnaAsync();
        await using (var scope = App.Services.CreateAsyncScope())
        {
            await using var db = App.Db();
            var ana = (await db.Members.SingleAsync(Ct)).Id;
            var today = Dates.FamilyToday(TimeProvider.System);
            var fund = await scope.ServiceProvider.GetRequiredService<WealthAccounts>().AddAsync(new("Crecimiento", AccountKind.Investment, "Fondora", null, true, null), Ct);
            var entries = scope.ServiceProvider.GetRequiredService<AccountEntries>();
            for (var i = 15; i >= 0; i--) // as wide as real ones
            {
                await entries.AddAsync(Guid.CreateVersion7(), fund.Id, new(today.AddMonths(-i), 128_000_000m + (i % 3 * 4_000_000m), 0m), ana, Ct);
            }
        }

        await tab.SetViewportSizeAsync(360, 844);
        await tab.GotoAsync("/wealth/investments");
        await Expect(tab.Locator(".investments-volatility")).ToBeVisibleAsync();
        Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.investments-group')].every(k => k.scrollWidth <= k.clientWidth)"));
        Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));

        await tab.Locator(".wealth-account-link").ClickAsync();
        await Expect(tab.Locator(".account-hero .rates-volatility")).ToHaveCountAsync(2);
        foreach (var width in (int[])[360, 390, 1280])
        {
            await tab.SetViewportSizeAsync(width, 844);
            var lines = await tab.EvaluateAsync<double[][]>(
                "() => ['.investments-rates dd:not(.rates-volatility)', '.rates-volatility'].map(s => [...document.querySelectorAll(s)].map(d => d.getBoundingClientRect().y))");
            Assert.Single(lines[0].Distinct()); // the three XIRRs
            Assert.Single(lines[1].Distinct());
            Assert.True(lines[1][0] > lines[0][0]);
            Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.investments-rates div')].every(k => k.scrollWidth <= k.clientWidth)"), $"cut off at {width}px");
        }
    }

    [BrowserFact]
    public async Task Actualizar_saldos_fits_a_phone_and_saves_the_accounts_typed_in()
    {
        var tab = await OpenWithAccountsAsync(390, 844, "/wealth/update", ".balances-date");

        await Expect(tab.Locator(".balances-row")).ToHaveCountAsync(6);
        Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        Assert.True(await tab.EvaluateAsync<bool>("() => [...document.querySelectorAll('.balances-class')].every(k => k.scrollWidth <= k.clientWidth)"));
        var row = tab.Locator(".balances-row", new() { HasText = "Conservador" });
        await tab.Locator(".balances-split-amount input").FillAsync("4000000"); // no budget here: typed
        await tab.Locator(".balances-split-button").ClickAsync();
        await Expect(row.Locator(".balances-part")).ToBeVisibleAsync();
        await Expect(tab.Locator(".balances-part")).ToHaveCountAsync(3);
        Assert.True((await tab.Locator(".balances-split-button").BoundingBoxAsync())!.Height >= 44);
        await tab.Locator(".split-history-one").ClickAsync(); // kept: who and how much, opening to what each account got
        await Expect(tab.Locator(".split-history-one")).ToContainTextAsync("4.000.000");
        await Expect(tab.Locator(".split-history-parts li")).ToHaveCountAsync(3);
        var last = (await tab.Locator(".split-history-one").BoundingBoxAsync())!;
        Assert.True(last.Height >= 44);
        Assert.True((await tab.Locator(".split-history-one svg").BoundingBoxAsync())!.X <= last.X + 24); // from the left, as the rows under it
        Assert.True((await row.Locator(".balances-use").BoundingBoxAsync())!.Height >= 44);
        Assert.True(await tab.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        await row.Locator(".balances-value input").FillAsync("15000000");
        await row.Locator(".balances-contribution input").FillAsync("500000");
        Assert.True((await tab.Locator(".balances-save").BoundingBoxAsync())!.Height >= 44);
        await tab.Locator(".balances-save").ClickAsync();

        await Expect(tab.Locator(".balances-row", new() { HasText = "Conservador" }).Locator(".wealth-detail")).ToContainTextAsync("15.000.000");
        await Expect(tab.Locator(".balances-row", new() { HasText = "Conservador" }).Locator(".balances-noted")).ToContainTextAsync("Aporte anotado el"); // not offered again
        await Expect(tab.Locator(".balances-use")).ToHaveCountAsync(1); // nor the pension's, noted before
    }

    [BrowserFact]
    public async Task Actualizar_saldos_shows_large_amounts_whole_beside_the_calculator_at_any_width()
    {
        var tab = await OpenWithAccountsAsync(1280, 844, "/wealth/update", ".balances-date");
        var row = tab.Locator(".balances-row", new() { HasText = "Conservador" });
        var (value, contribution) = (row.Locator(".balances-value input"), row.Locator(".balances-contribution input"));
        await value.FillAsync("230000000");
        await Expect(value).ToHaveValueAsync("230.000.000");
        await contribution.FillAsync("12500000");
        await Expect(contribution).ToHaveValueAsync("12.500.000");

        foreach (var width in new[] { 1280, 1279, 860, 859, 360 }) // each side of the two breakpoints, and a phone
        {
            await tab.SetViewportSizeAsync(width, 844);
            foreach (var field in new[] { value, contribution })
            {
                Assert.True(await field.EvaluateAsync<bool>("i => i.scrollWidth <= i.clientWidth"), $"cut off at {width}px");
            }
        }
    }

    private async Task<IPage> OpenWithAccountsAsync(int width, int height, string address = "/wealth", string shown = ".wealth-hero")
    {
        var tab = await PairAnaAsync();
        await tab.SetViewportSizeAsync(width, height);
        await AccountsAsync();
        await tab.GotoAsync(address);
        await Expect(tab.Locator(shown)).ToBeVisibleAsync();
        return tab;
    }

    // A bank account, two portfolios at one provider and a pension (their returns followed), a flat and a loan, each
    // noted a year ago and today, so every XIRR shows whatever the day; the pension with amounts as wide as real ones.
    private async Task AccountsAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var accounts = services.GetRequiredService<WealthAccounts>();
        var entries = services.GetRequiredService<AccountEntries>();
        await using var db = App.Db();
        var ana = (await db.Members.SingleAsync(Ct)).Id;
        var today = Dates.FamilyToday(TimeProvider.System);
        foreach (var (name, kind, institution, first, value, contribution, followed) in new (string, AccountKind, string?, decimal, decimal, decimal, bool)[]
                 {
                     ("Cuenta de ahorros", AccountKind.Bank, null, 8_700_000m, 9_200_000m, 0m, false),
                     ("Conservador", AccountKind.Investment, "Fondora", 13_600_000m, 14_100_000m, 0m, true),
                     ("Moderado", AccountKind.Investment, "Fondora", 21_200_000m, 21_700_000m, 0m, true),
                     ("Pensión voluntaria", AccountKind.Pension, null, 40_000_000m, 51_100_000m, 7_500_000m, true),
                     ("Apartamento", AccountKind.Asset, null, 229_500_000m, 230_000_000m, 0m, false),
                     ("Crédito del carro", AccountKind.Debt, null, 9_500_000m, 10_000_000m, 0m, false),
                 })
        {
            var account = await accounts.AddAsync(new(name, kind, institution, null, followed, null), Ct);
            await entries.AddAsync(Guid.CreateVersion7(), account.Id, new(today.AddYears(-1), first, 0m), ana, Ct);
            await entries.AddAsync(Guid.CreateVersion7(), account.Id, new(today, value, contribution), ana, Ct);
        }
    }
}
