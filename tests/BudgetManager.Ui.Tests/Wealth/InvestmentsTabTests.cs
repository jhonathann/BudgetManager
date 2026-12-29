using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Wealth;

/// <summary>«Patrimonio · Inversiones» (D35, #180) and the page's two tabs. Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class InvestmentsTabTests : UiTestContext
{
    private const string Focus = "Blazor._internal.domWrapper.focus";
    private static readonly Guid Luis = Guid.CreateVersion7();
    private static readonly ReturnsResponse NoReturns = new(0m, 0m, 0m, null, null, null);

    private static readonly AccountResponse Conservative = Followed("Conservador", "Fondora", Member.MemberId, new(10_000_000m, 11_240_000m, 1_240_000m, 0.124m, 0.089m, 0.071m));
    private static readonly AccountResponse Moderate = Followed("Moderado", "Fondora", Luis, new(20_000_000m, 19_400_000m, -600_000m, -0.03m, -0.032m, null));
    private static readonly AccountResponse Closed = Followed("Cerrado", "Fondora", null, new(-50_000m, 0m, 50_000m, null, 0.041m, null)) with { Archived = true };
    private static readonly AccountResponse Cdt = Followed("CDT", null, null, new(5_000_000m, 5_100_000m, 100_000m, 0.02m, null, null));
    private static readonly AccountResponse Bank = new(Guid.CreateVersion7(), "Cuenta de ahorros", AccountKind.Bank, null, null, false, null, false, new(2026, 12, 1), 9_000_000m, null, 9_000_000m);

    private static readonly ReturnsResponse FondoraTotal = new(29_950_000m, 30_640_000m, 690_000m, 0.023m, 0.052m, 0.04m);
    private static readonly ReturnsResponse All = new(34_950_000m, 35_740_000m, 790_000m, 0.0226m, 0.048m, null);

    // Fifteen months, October 2025 to December 2026: $ 1.000.000 more put in and $ 1.100.000 more worth each month.
    private static readonly InvestedMonthResponse[] Months =
        [.. Enumerable.Range(0, 15).Select(i => new InvestedMonthResponse(new DateOnly(2025, 10, 1).AddMonths(i), 20_000_000m + (i * 1_000_000m), 20_000_000m + (i * 1_100_000m)))];

    private static AccountResponse Followed(string name, string? institution, Guid? owner, ReturnsResponse returns) =>
        new(Guid.CreateVersion7(), name, AccountKind.Investment, institution, owner, true, null, false, new(2026, 12, 1), returns.Value, returns, returns.Value);

    private static WealthResponse Wealth(IReadOnlyList<InvestedMonthResponse>? months = null) => new(
        44_740_000m, [Cdt, Closed, Conservative, Bank, Moderate], All,
        [new("Fondora", [Closed.Id, Conservative.Id, Moderate.Id], FondoraTotal), new(null, [Cdt.Id], Cdt.Returns!)],
        [new NetWorthMonthResponse(new(2026, 12, 1), 44_740_000m)], months ?? Months);

    public InvestmentsTabTests()
    {
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { new(Member.MemberId, "Ana", true, "#7FB2FF"), new(Luis, "Luis", true, "#F5C451") });
        Api.Answer("api/wealth", Wealth());
    }

    // ---- The tabs

    [Fact]
    public void The_page_opens_on_resumen_and_inversiones_has_its_own_address()
    {
        var page = Open("/wealth");
        Assert.Equal(("true", "false"), Selected(page));
        Assert.Empty(page.FindAll(".investments-hero"));

        Tab(page, "Inversiones").Click();

        page.WaitForAssertion(() => Assert.Equal(("false", "true"), Selected(page)));
        Assert.EndsWith("/wealth/investments", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
        Assert.NotNull(page.Find(".investments-hero"));
        Assert.Equal("wealth-tab-investments", page.Find("[role=tabpanel]").GetAttribute("aria-labelledby"));
        Assert.Single(Api.To("api/wealth")); // the same page: nothing loaded again
        Tab(page, "Resumen").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".wealth-hero:not(.investments-hero)")));
    }

    [Fact]
    public void Its_address_opens_on_inversiones_and_clicking_the_tab_shown_changes_nothing()
    {
        var page = Open("/wealth/investments");
        var address = Services.GetRequiredService<NavigationManager>().Uri;

        Tab(page, "Inversiones").Click();

        Assert.Equal(("false", "true"), Selected(page));
        Assert.Equal(address, Services.GetRequiredService<NavigationManager>().Uri);
        Assert.Equal(["-1", "0"], page.FindAll("[role=tab]").Select(t => t.GetAttribute("tabindex"))); // one Tab stop: the tab shown
    }

    [Theory]
    [InlineData("ArrowRight", true)]
    [InlineData("ArrowLeft", true)]
    [InlineData("End", true)]
    [InlineData("Home", false)] // already on the first
    [InlineData("a", false)]
    public void The_keys_move_to_the_other_tab_and_give_it_the_focus(string key, bool moves)
    {
        var page = Open("/wealth");

        page.Find("[role=tablist]").KeyDown(new KeyboardEventArgs { Key = key });

        page.WaitForAssertion(() => Assert.Equal(moves ? ("false", "true") : ("true", "false"), Selected(page)));
        Assert.Equal(moves ? 1 : 0, Calls(Focus));
        if (moves)
        {
            page.Find("[role=tablist]").KeyDown(new KeyboardEventArgs { Key = "Home" });
            page.WaitForAssertion(() => Assert.Equal(("true", "false"), Selected(page)));
            Assert.Equal(2, Calls(Focus));
        }
    }

    [Fact]
    public void Leaving_the_page_stops_following_its_address()
    {
        var page = Open("/wealth");
        var navigation = Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[role=tablist]")));

        navigation.NavigateTo("/wealth/investments"); // a new page, on its own tab
        page.WaitForAssertion(() => Assert.Equal(("false", "true"), Selected(page)));
    }

    // ---- What the followed accounts earned

    [Fact]
    public void The_totals_show_the_value_what_was_put_in_the_gain_and_both_rates()
    {
        var page = Open("/wealth/investments");

        var hero = page.Find(".investments-hero");
        Assert.Equal("$ 35.740.000", Clean(hero.QuerySelector(".investments-value")!.TextContent));
        Assert.Equal("Aportado $ 34.950.000 · Ganancia + $ 790.000 (+2,3 %)", Clean(hero.QuerySelector(".investments-gain")!.TextContent));
        Assert.Equal("4,8 %", Clean(hero.QuerySelector(".investments-xirr")!.TextContent));
        Assert.Equal("—", Clean(hero.QuerySelector(".investments-recent-xirr")!.TextContent)); // nothing goes back 6 months
    }

    [Fact]
    public void The_chart_draws_the_value_and_what_was_put_in_over_the_period_chosen()
    {
        var page = Open("/wealth/investments");

        Assert.Equal(12, page.FindAll(".line-chart-point.invested-value").Count); // 12 months to start with
        Assert.Equal(12, page.FindAll(".line-chart-point.invested-putin").Count);
        Assert.Single(page.FindAll(".line-chart-area.invested-value"));
        Assert.Empty(page.FindAll(".line-chart-area.invested-putin")); // only the value has its area
        Assert.Equal("Diciembre de 2026: valor $ 35.400.000, aportado $ 34.000.000", Spaces(page.Find(".line-chart-slider").GetAttribute("aria-valuetext")!));
        Assert.Equal("Valor y aportado mes a mes", page.Find(".line-chart-slider").GetAttribute("aria-label"));

        page.FindAll(".wealth-periods .mud-radio").Single(r => r.TextContent.Trim() == "Todo").QuerySelector("input")!.Click();

        page.WaitForAssertion(() => Assert.Equal(15, page.FindAll(".line-chart-point.invested-value").Count));
        page.FindAll(".line-chart-hit")[0].MouseEnter(); // October 2025
        Assert.Equal("Octubre de 2025 Valor $ 20.000.000 Aportado $ 20.000.000", Clean(page.Find(".line-chart-tip").TextContent));
    }

    [Fact]
    public void The_period_is_the_one_chosen_on_resumen()
    {
        var page = Open("/wealth");
        page.FindAll(".wealth-periods .mud-radio").Single(r => r.TextContent.Trim() == "Este año").QuerySelector("input")!.Click();

        Tab(page, "Inversiones").Click();

        page.WaitForAssertion(() => Assert.Equal(12, page.FindAll(".line-chart-point.invested-value").Count)); // January to December 2026
        Assert.Equal("Ene", page.FindAll(".line-chart-months span")[0].TextContent);
    }

    [Fact]
    public void Without_records_there_is_no_chart()
    {
        Api.Answer("api/wealth", Wealth(months: []));

        var page = Open("/wealth/investments");

        Assert.NotNull(page.Find(".investments-hero"));
        Assert.Empty(page.FindAll(".line-chart, .investments-legend"));
    }

    // ---- The accounts by group

    [Fact]
    public void Each_group_shows_what_it_earned_together_and_each_account_archived_ones_too()
    {
        var page = Open("/wealth/investments");

        var groups = page.FindAll(".investments-group");
        Assert.Equal(["Fondora $ 30.640.000", "Sin institución $ 5.100.000"], groups.Select(g => Clean(g.QuerySelector("h2")!.TextContent)));
        Assert.Equal("Aportado $ 29.950.000 · Ganancia + $ 690.000 (+2,3 %) · XIRR 5,2 %", Clean(groups[0].QuerySelector(".investments-group-figures")!.TextContent));
        var rows = groups[0].QuerySelectorAll("tbody tr");
        Assert.Equal(
            [
                "Cerrado Archivado Familia -$ 50.000 $ 0 + $ 50.000 4,1 %",
                "Conservador Ana $ 10.000.000 $ 11.240.000 + $ 1.240.000 8,9 %",
                "Moderado Luis $ 20.000.000 $ 19.400.000 − $ 600.000 −3,2 %",
            ],
            rows.Select(Row));
        Assert.Contains("archived", rows[0].ClassList);
        Assert.Equal("up", rows[1].QuerySelectorAll("td")[3].ClassList.Single(c => c is "up" or "down" or "flat"));
        Assert.Equal("down", rows[2].QuerySelectorAll("td")[3].ClassList.Single(c => c is "up" or "down" or "flat"));
        Assert.Equal("CDT Familia $ 5.000.000 $ 5.100.000 + $ 100.000 —", Row(groups[1].QuerySelector("tbody tr")!)); // too soon for a rate
        Assert.DoesNotContain("Cuenta de ahorros", page.Find(".wealth-sections").TextContent, StringComparison.Ordinal); // not followed
    }

    [Fact]
    public void A_group_with_nothing_left_put_in_shows_its_gain_without_a_share()
    {
        Api.Answer("api/wealth", Wealth() with { FollowedGroups = [new("Fondora", [Closed.Id], Closed.Returns!)] });

        var page = Open("/wealth/investments");

        Assert.Equal("Aportado -$ 50.000 · Ganancia + $ 50.000 · XIRR 4,1 %", Clean(page.Find(".investments-group-figures").TextContent));
    }

    [Theory]
    [InlineData(false, "Aún no hay cuentas que sigan su rentabilidad. Quien administra el presupuesto lo activa en cada cuenta.")]
    [InlineData(true, "Aún no hay cuentas que sigan su rentabilidad. Actívalo al editar una cuenta, con «Seguir su rentabilidad».")]
    public void With_no_account_followed_it_says_how_one_is(bool admin, string text)
    {
        Api.Answer("api/me", admin ? Member with { Role = MemberRole.Admin } : Member);
        Api.Answer("api/wealth", new WealthResponse(9_000_000m, [Bank], NoReturns, [], [new NetWorthMonthResponse(new(2026, 12, 1), 9_000_000m)], []));

        var page = Open("/wealth/investments");

        Assert.Equal(text, Clean(page.Find(".empty").TextContent));
    }

    // ---- Helpers

    private static (string?, string?) Selected(IRenderedComponent<Routes> page) =>
        (Tab(page, "Resumen").GetAttribute("aria-selected"), Tab(page, "Inversiones").GetAttribute("aria-selected"));

    private static AngleSharp.Dom.IElement Tab(IRenderedComponent<Routes> page, string name) =>
        page.FindAll("[role=tab]").Single(t => t.TextContent.Trim() == name);

    // A row's cells as read on a wide screen: the owner's column, not the copy under the name a phone shows.
    private static string Row(AngleSharp.Dom.IElement row)
    {
        var name = Clean(string.Concat(row.QuerySelector("th")!.ChildNodes
            .Where(n => n is not AngleSharp.Dom.IElement e || !e.ClassList.Contains("wealth-owner-under")).Select(n => n.TextContent)));
        return Clean($"{name} {string.Join(" ", row.QuerySelectorAll("td").Select(c => c.TextContent))}");
    }

    private IRenderedComponent<Routes> Open(string address)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".wealth-hero, .empty")));
        return page;
    }
}
