using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Wealth;

/// <summary>«Patrimonio · Resumen» (D35, #179). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class WealthPageTests : UiTestContext
{
    private static readonly Guid Luis = Guid.CreateVersion7();
    private static readonly ReturnsResponse NoReturns = new(0m, 0m, 0m, null, null, null);

    // Net worth rose $ 1.000.000 a month, from $ 310.900.000 in January 2025 to $ 333.900.000 in December 2026.
    private static readonly NetWorthMonthResponse[] Months =
        [.. Enumerable.Range(0, 24).Select(i => new NetWorthMonthResponse(new DateOnly(2025, 1, 1).AddMonths(i), 310_900_000m + (i * 1_000_000m)))];

    private static AccountResponse Account(string name, AccountKind kind, decimal value, decimal? atMonthStart, string? institution = null, Guid? owner = null, DateOnly? latestOn = null, bool archived = false) =>
        new(Guid.CreateVersion7(), name, kind, institution, owner, false, null, archived, latestOn ?? new DateOnly(2026, 12, 1), value, null, atMonthStart);

    private static WealthResponse Wealth(params AccountResponse[] accounts) => new(333_900_000m, accounts, NoReturns, [], Months);

    private static WealthResponse Family() => Wealth(
        Account("Cuenta de ahorros", AccountKind.Bank, 9_200_000m, 8_400_000m, owner: Member.MemberId),
        Account("Efectivo", AccountKind.Cash, 400_000m, 400_000m),
        Account("Fondo de emergencia", AccountKind.Savings, 30_000_000m, 29_400_000m, institution: "Fiducia"),
        Account("Conservador", AccountKind.Investment, 14_100_000m, 13_700_000m, institution: "Fondora", owner: Member.MemberId),
        Account("Moderado", AccountKind.Investment, 21_700_000m, 21_000_000m, institution: "Fondora", owner: Luis),
        Account("CDT", AccountKind.Investment, 38_500_000m, null), // noted for the first time this month
        Account("Crédito del carro", AccountKind.Debt, 10_000_000m, 10_600_000m),
        Account("Apartamento", AccountKind.Asset, 230_000_000m, 230_000_000m, latestOn: new DateOnly(2026, 6, 10)),
        Account("Vieja", AccountKind.Bank, 0m, 0m, archived: true));

    public WealthPageTests() =>
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { new(Member.MemberId, "Ana", true, "#7FB2FF"), new(Luis, "Luis", true, "#F5C451") });

    [Fact]
    public void Net_worth_shows_with_its_change_this_month_and_in_12_months()
    {
        Api.Answer("api/wealth", Family());

        var page = Open();

        Assert.Equal("Patrimonio", page.Find("h1").TextContent);
        Assert.Equal("$ 333.900.000", Text(page.Find(".wealth-hero"), ".wealth-networth"));
        Assert.Equal("+ $ 1.000.000 este mes · + $ 12.000.000 en 12 meses", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal(["12 meses", "Este año", "Todo"], page.FindAll(".wealth-period").Select(b => b.TextContent));
        Assert.Equal("true", page.Find(".wealth-period.chosen").GetAttribute("aria-checked"));
        Assert.Equal(12, page.FindAll(".networth-point").Count);
    }

    [Fact]
    public void The_period_chosen_sets_the_chart_s_months_and_the_change()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();

        Period(page, "Todo");

        Assert.Equal(24, page.FindAll(".networth-point").Count);
        Assert.Equal("+ $ 1.000.000 este mes · + $ 23.000.000 desde enero de 2025", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal(["2025", "2026"], page.FindAll(".networth-months span").Select(s => s.TextContent).Where(t => t.Length > 0));

        Period(page, "Este año");

        Assert.Equal(12, page.FindAll(".networth-point").Count); // January to December 2026
        Assert.Equal("+ $ 1.000.000 este mes · + $ 12.000.000 en el año", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal("Ene", page.FindAll(".networth-months span")[0].TextContent);
    }

    [Fact]
    public void A_month_s_figures_show_on_hover_or_focus_and_leave_with_it()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();
        var point = page.FindAll(".networth-point")[10]; // November 2026

        Assert.Equal("Noviembre de 2026: $ 332.900.000, + $ 1.000.000 frente al mes anterior", Spaces(point.GetAttribute("aria-label")!));
        point.Focus();

        Assert.Equal(("Noviembre de 2026", "$ 332.900.000", "+ $ 1.000.000 frente al mes anterior"), Tip(page));

        page.FindAll(".networth-point")[10].Blur();
        Assert.Empty(page.FindAll(".networth-tip"));

        page.FindAll(".networth-hit")[0].MouseEnter(); // January 2026, the first of the 12
        Assert.Equal(("Enero de 2026", "$ 322.900.000", "+ $ 1.000.000 frente al mes anterior"), Tip(page));
        page.Find(".networth-chart").MouseLeave();
        Assert.Empty(page.FindAll(".networth-tip"));
    }

    [Fact]
    public void What_it_is_made_of_shows_each_kind_s_amount_and_share_of_what_the_family_has()
    {
        Api.Answer("api/wealth", Family());

        var page = Open();

        Assert.Equal(
            [
                "Disponible $ 9.600.000 · 3 %", "Ahorro y fondos $ 30.000.000 · 9 %", "Inversiones $ 74.300.000 · 22 %",
                "Bienes $ 230.000.000 · 67 %", "Deudas -$ 10.000.000 · 3 %",
            ],
            page.FindAll(".wealth-composition-row").Select(r => Clean(r.TextContent)));
    }

    [Fact]
    public void Every_active_account_shows_by_kind_with_its_owner_its_value_and_its_change_this_month()
    {
        Api.Answer("api/wealth", Family());

        var page = Open();

        Assert.Equal(["Disponible $ 9.600.000", "Ahorro y fondos $ 30.000.000", "Inversiones $ 74.300.000", "Bienes $ 230.000.000", "Deudas -$ 10.000.000"],
            page.FindAll(".wealth-kind-head").Select(h => Clean(h.TextContent)));
        Assert.Equal(
            [
                "Cuenta de ahorros | Ana | $ 9.200.000 | + $ 800.000",
                "Efectivo | Familia | $ 400.000 | 0",
                "Fondo de emergencia · Fiducia | Familia | $ 30.000.000 | + $ 600.000", // one account at its provider: its own line
                "Fondora 2 cuentas | Ana, Luis | $ 35.800.000 | + $ 1.100.000", // a provider's accounts, then those with none
                "CDT | Familia | $ 38.500.000 | —", // nothing from before this month
                "Apartamento | Familia | $ 230.000.000 | Jun 2026", // an asset: when its value was last set
                "Crédito del carro | Familia | -$ 10.000.000 | + $ 600.000", // owing less is net worth up
            ],
            page.FindAll(".wealth-table tbody tr").Select(Row));
        Assert.DoesNotContain("Vieja", page.Markup); // archived
        Assert.Equal("up", Classes(page.FindAll(".wealth-table tbody tr")[0], ".wealth-change"));
    }

    [Fact]
    public void A_provider_s_line_opens_to_its_accounts_and_closes()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();
        var toggle = page.Find(".wealth-group-toggle");

        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        toggle.Click();

        Assert.Equal("true", page.Find(".wealth-group-toggle").GetAttribute("aria-expanded"));
        Assert.Equal(["Conservador | Ana | $ 14.100.000 | + $ 400.000", "Moderado | Luis | $ 21.700.000 | + $ 700.000"],
            page.FindAll(".wealth-account").Select(Row));

        page.Find(".wealth-group-toggle").Click();
        Assert.Empty(page.FindAll(".wealth-account"));
    }

    [Fact]
    public void With_no_active_account_it_says_there_are_none_yet()
    {
        Api.Answer("api/wealth", new WealthResponse(0m, [Account("Vieja", AccountKind.Bank, 0m, 0m, archived: true)], NoReturns, [], []));

        var page = Open();

        Assert.Equal("Aún no hay cuentas en Patrimonio.", page.Find(".empty").TextContent);
        Assert.Empty(page.FindAll(".wealth-hero"));
    }

    [Fact]
    public void Without_a_month_before_it_shows_no_change_and_no_chart_for_one_month()
    {
        Api.Answer("api/wealth", new WealthResponse(9_200_000m, [Account("Cuenta", AccountKind.Bank, 9_200_000m, null)], NoReturns, [],
            [new NetWorthMonthResponse(new DateOnly(2026, 12, 1), 9_200_000m)]));

        var page = Open();

        Assert.Equal("Lo que tienes − lo que debes", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Single(page.FindAll(".networth-point")); // one month: a point, no line
        Assert.Empty(page.FindAll(".networth-line"));
    }

    [Fact]
    public void Owing_more_than_the_family_has_and_the_odd_cases_read_plainly()
    {
        Api.Answer("api/wealth", new WealthResponse(-5_000_000m,
            [
                Account("Tarjeta", AccountKind.CreditCard, 2_000_000m, 1_500_000m, institution: "Banco", owner: Guid.CreateVersion7()), // a name not known
                Account("Préstamo", AccountKind.Debt, 3_000_000m, null, institution: "Banco"), // new this month: the group's change is unknown
                Account("Lote", AccountKind.Asset, 0m, null, latestOn: null) with { LatestOn = null }, // no value set yet
            ],
            NoReturns, [], Months));

        var page = Open();

        Assert.Contains("danger", page.Find(".wealth-networth").ClassList);
        Assert.Equal(["Bienes $ 0 · 0 %", "Deudas -$ 5.000.000 · 0 %"], page.FindAll(".wealth-composition-row").Select(r => Clean(r.TextContent))); // nothing held
        Assert.Equal(["Lote | Familia | $ 0 | —", "Banco 2 cuentas | —, Familia | -$ 5.000.000 | —"], page.FindAll(".wealth-table tbody tr").Select(Row));
        page.Find(".wealth-group-toggle").Click();
        Assert.Equal(["Tarjeta | — | -$ 2.000.000 | − $ 500.000", "Préstamo | Familia | -$ 3.000.000 | —"], page.FindAll(".wealth-account").Select(Row));
        Assert.Equal("down", Classes(page.FindAll(".wealth-account")[0], ".wealth-change"));
    }

    [Fact]
    public void A_load_that_fails_offers_to_try_again()
    {
        Api.Respond("api/wealth", System.Net.HttpStatusCode.InternalServerError);

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar el patrimonio.", page.Markup));
    }

    [Fact]
    public void Patrimonio_is_in_the_sidebar()
    {
        Api.Answer("api/wealth", Family());

        var page = Open();

        Assert.Contains(page.FindAll(".shell-sidebar nav a"), a => a.TextContent.Trim() == "Patrimonio" && a.GetAttribute("href") == "wealth");
    }

    private static (string, string, string) Tip(IRenderedComponent<Routes> page)
    {
        var tip = page.Find(".networth-tip");
        return (Text(tip, ".networth-tip-month"), Text(tip, ".networth-tip-value"), Text(tip, ".networth-tip-change"));
    }

    private static void Period(IRenderedComponent<Routes> page, string text) =>
        page.FindAll(".wealth-period").Single(b => b.TextContent == text).Click();

    // A row's cells as read on a wide screen: the owner's column, not the copy under the name a phone shows.
    private static string Row(AngleSharp.Dom.IElement row) =>
        string.Join(" | ", row.Children.Select(c => Clean(string.Concat(c.ChildNodes.Where(n => n is not AngleSharp.Dom.IElement e || !e.ClassList.Contains("wealth-owner-under")).Select(n => n.TextContent)))));

    private static string Classes(AngleSharp.Dom.IElement scope, string selector) =>
        string.Join(' ', scope.QuerySelector(selector)!.ClassList.Where(c => c is "up" or "down" or "flat"));

    private static string Text(AngleSharp.Dom.IElement scope, string selector) => Clean(scope.QuerySelector(selector)!.TextContent);

    private IRenderedComponent<Routes> Navigate(string address = "/wealth")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open(string address = "/wealth")
    {
        var page = Navigate(address);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".wealth-hero, .empty")));
        return page;
    }
}
