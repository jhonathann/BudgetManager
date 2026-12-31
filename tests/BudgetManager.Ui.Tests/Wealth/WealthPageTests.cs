using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Wealth;

/// <summary>«Patrimonio · Resumen» (D35, #179). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class WealthPageTests : UiTestContext
{
    private static readonly Guid Luis = Guid.CreateVersion7();
    private static readonly ReturnsResponse NoReturns = new(0m, 0m, 0m, null, null, null, null);

    // Net worth rose $ 1.000.000 a month, from $ 310.900.000 in January 2025 to $ 333.900.000 in December 2026.
    private static readonly NetWorthMonthResponse[] Months =
        [.. Enumerable.Range(0, 24).Select(i => new NetWorthMonthResponse(new DateOnly(2025, 1, 1).AddMonths(i), 310_900_000m + (i * 1_000_000m)))];

    private static AccountResponse Account(string name, AccountKind kind, decimal value, decimal? atMonthStart, string? institution = null, Guid? owner = null, DateOnly? latestOn = null, bool archived = false) =>
        new(Guid.CreateVersion7(), name, kind, institution, owner, false, null, archived, latestOn ?? new DateOnly(2026, 12, 1), value, null, atMonthStart);

    private static WealthResponse Wealth(params AccountResponse[] accounts) => new(333_900_000m, accounts, NoReturns, [], Months, []);

    // From March 2026 to March 2027, $ 1.000.000 more each month.
    private static NetWorthMonthResponse[] Rising(DateOnly first, int count, decimal start = 100_000_000m) =>
        [.. Enumerable.Range(0, count).Select(i => new NetWorthMonthResponse(first.AddMonths(i), start + (i * 1_000_000m)))];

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
        Assert.Equal(["12 meses", "Este año", "Todo"], page.FindAll(".wealth-periods .mud-radio").Select(r => r.TextContent.Trim()));
        Assert.Equal("12 meses", Chosen(page));
        Assert.Equal(12, page.FindAll(".line-chart-point").Count);
    }

    [Fact]
    public void The_period_chosen_sets_the_chart_s_months_and_the_change()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();

        Period(page, "Todo");

        Assert.Equal(24, page.FindAll(".line-chart-point").Count);
        Assert.Equal("+ $ 1.000.000 este mes · + $ 23.000.000 frente a enero de 2025", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal(["2025", "2026"], page.FindAll(".line-chart-months span").Select(s => s.TextContent).Where(t => t.Length > 0));

        Period(page, "Este año");

        Assert.Equal(12, page.FindAll(".line-chart-point").Count); // January to December 2026
        Assert.Equal("+ $ 1.000.000 este mes · + $ 12.000.000 en el año", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal("Ene", page.FindAll(".line-chart-months span")[0].TextContent);
    }

    [Fact]
    public void The_chart_is_a_slider_for_the_keyboard_and_screen_readers_each_month_its_value()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();
        var slider = page.Find(".line-chart input[type=range]");

        Assert.Equal(("0", "11", "11", "Patrimonio neto mes a mes"), (slider.GetAttribute("min"), slider.GetAttribute("max"), slider.GetAttribute("value"), slider.GetAttribute("aria-label")));
        Assert.Equal("Diciembre de 2026: $ 333.900.000, + $ 1.000.000 frente al mes anterior", Spaces(slider.GetAttribute("aria-valuetext")!));
        Assert.Equal("true", page.Find(".line-chart-drawing").GetAttribute("aria-hidden")); // the slider says it all
        slider.Focus();

        Assert.Equal(("Diciembre de 2026", "$ 333.900.000", "+ $ 1.000.000 frente al mes anterior"), Tip(page)); // the latest first

        page.Find(".line-chart input[type=range]").Input("10"); // an arrow, Home, End or a swipe moves it
        Assert.Equal("Noviembre de 2026", Tip(page).Item1);
        Assert.StartsWith("Noviembre de 2026:", page.Find(".line-chart input[type=range]").GetAttribute("aria-valuetext"), StringComparison.Ordinal);
        page.Find(".line-chart input[type=range]").Input("12"); // past the last: ignored
        page.Find(".line-chart input[type=range]").Input("x");
        Assert.Equal("Noviembre de 2026", Tip(page).Item1);

        page.Find(".line-chart input[type=range]").Blur();
        Assert.Empty(page.FindAll(".line-chart-tip"));
    }

    [Fact]
    public void A_month_s_figures_show_on_hover_and_leave_with_the_mouse()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();

        page.FindAll(".line-chart-hit")[0].MouseEnter(); // January 2026, the first of the 12
        Assert.Equal(("Enero de 2026", "$ 322.900.000", "+ $ 1.000.000 frente al mes anterior"), Tip(page));
        Assert.Contains("shown", page.FindAll(".line-chart-point")[0].ClassList);
        page.Find(".line-chart").MouseLeave();
        Assert.Empty(page.FindAll(".line-chart-tip"));
    }

    [Fact]
    public void Another_period_keeps_the_month_shown_where_it_is_or_puts_it_away()
    {
        Api.Answer("api/wealth", Wealth(Account("Cuenta", AccountKind.Bank, 126_000_000m, 125_000_000m)) with { Months = Rising(new DateOnly(2025, 1, 1), 27) });
        var page = Open();
        page.FindAll(".line-chart-hit")[11].MouseEnter(); // March 2027, the 12th

        Period(page, "Este año"); // January to March

        Assert.Equal("Marzo de 2027", Tip(page).Item1); // still March, now the 3rd
        Assert.Contains("shown", page.FindAll(".line-chart-point")[2].ClassList);

        Period(page, "12 meses");
        page.FindAll(".line-chart-hit")[0].MouseEnter(); // April 2026
        Period(page, "Este año");

        Assert.Empty(page.FindAll(".line-chart-tip"));
    }

    [Fact]
    public void A_long_history_labels_each_january_and_the_first_month_only_when_no_january_is_near()
    {
        Api.Answer("api/wealth", Wealth(Account("Cuenta", AccountKind.Bank, 1m, 1m)) with { Months = Rising(new DateOnly(2024, 11, 1), 26) }); // November 2024 to December 2026
        var page = Open();

        Period(page, "Todo");

        Assert.Equal(["2025", "2026"], page.FindAll(".line-chart-months span").Select(m => m.TextContent).Where(t => t.Length > 0)); // not 2024: January 2025 is two months on
        page.FindAll(".line-chart-hit")[0].MouseEnter(); // the first month: nothing before it
        Assert.Equal("Noviembre de 2024: $ 100.000.000", Spaces(page.Find(".line-chart input[type=range]").GetAttribute("aria-valuetext")!));
        Assert.Empty(page.FindAll(".line-chart-tip-change"));
    }

    [Fact]
    public void A_long_history_starting_midyear_labels_its_first_month_s_year()
    {
        Api.Answer("api/wealth", Wealth(Account("Cuenta", AccountKind.Bank, 1m, 1m)) with { Months = Rising(new DateOnly(2024, 6, 1), 31) }); // June 2024 to December 2026
        var page = Open();

        Period(page, "Todo");

        Assert.Equal(["2024", "2025", "2026"], page.FindAll(".line-chart-months span").Select(m => m.TextContent).Where(t => t.Length > 0));
    }

    [Fact]
    public void The_chart_s_months_sit_against_round_figures_around_them()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();

        Assert.Equal(["$ 320 M", "$ 325 M", "$ 330 M", "$ 335 M"], page.FindAll(".line-chart-tick").Select(t => Spaces(t.TextContent)));
        var points = page.FindAll(".line-chart-point"); // from $ 322.900.000 to $ 333.900.000
        Assert.Equal(("left: 1.88%; top: 76.58%", "left: 98.13%; top: 13.02%"), (points[0].GetAttribute("style"), points[^1].GetAttribute("style")));
    }

    [Fact]
    public void Months_of_equal_value_draw_a_line_across_the_middle()
    {
        Api.Answer("api/wealth", new WealthResponse(5_000_000m, [Account("Cuenta", AccountKind.Bank, 5_000_000m, 5_000_000m)], NoReturns, [],
            [.. Enumerable.Range(0, 3).Select(i => new NetWorthMonthResponse(new DateOnly(2026, 10, 1).AddMonths(i), 5_000_000m))], []));

        var page = Open();

        Assert.All(page.FindAll(".line-chart-point"), p => Assert.EndsWith("top: 50%", p.GetAttribute("style"), StringComparison.Ordinal));
        Assert.NotEmpty(page.FindAll(".line-chart-line"));
        Assert.Equal("+ $ 0 este mes · + $ 0 frente a octubre de 2026", Text(page.Find(".wealth-hero"), ".wealth-changes"));
    }

    [Fact]
    public void This_month_is_the_family_s_from_the_api_whatever_the_device_s_clock()
    {
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 5, 12, 0, 0, TimeSpan.Zero)); // a device already in January
        Api.Answer("api/wealth", Family()); // the family's last month: December 2026

        var page = Open();

        Assert.Equal("+ $ 1.000.000 este mes · + $ 12.000.000 en 12 meses", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal(12, page.FindAll(".line-chart-point").Count);
    }

    [Fact]
    public void This_year_counts_from_last_december_and_12_months_from_a_year_ago()
    {
        Api.Answer("api/wealth", Wealth(Account("Cuenta", AccountKind.Bank, 126_000_000m, 125_000_000m)) with { Months = Rising(new DateOnly(2025, 1, 1), 27) }); // to March 2027

        var page = Open();

        Assert.Equal("+ $ 1.000.000 este mes · + $ 12.000.000 en 12 meses", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal(["Abr", "Mar"], new[] { page.FindAll(".line-chart-months span")[0].TextContent, page.FindAll(".line-chart-months span")[^1].TextContent });

        Period(page, "Este año");

        Assert.Equal("+ $ 1.000.000 este mes · + $ 3.000.000 en el año", Text(page.Find(".wealth-hero"), ".wealth-changes")); // from December 2026
        Assert.Equal(["Ene", "Feb", "Mar"], page.FindAll(".line-chart-months span").Select(m => m.TextContent));
    }

    [Fact]
    public void A_history_shorter_than_the_period_is_compared_with_its_first_month()
    {
        Api.Answer("api/wealth", Wealth(Account("Cuenta", AccountKind.Bank, 109_000_000m, 108_000_000m)) with { Months = Rising(new DateOnly(2026, 3, 1), 10) }); // March to December

        var page = Open();

        Assert.Equal("+ $ 1.000.000 este mes · + $ 9.000.000 frente a marzo de 2026", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Equal(10, page.FindAll(".line-chart-point").Count);
    }

    [Fact]
    public void What_it_is_made_of_shows_each_kind_s_amount_and_share_of_what_the_family_has()
    {
        Api.Answer("api/wealth", Family());

        var page = Open();

        Assert.Equal(
            [
                "Disponible $ 9.600.000 · 3 %", "Ahorro y fondos $ 30.000.000 · 9 %", "Inversiones $ 74.300.000 · 21 %", // they add up to 100
                "Bienes $ 230.000.000 · 67 %", "Deudas -$ 10.000.000 · 3 %",
            ],
            page.FindAll(".wealth-composition-row").Select(r => Clean(r.TextContent)));
    }

    private static IEnumerable<string> Kinds(IRenderedComponent<Routes> page, int column) =>
        page.FindAll(".wealth-column")[column].QuerySelectorAll(".wealth-section-head").Select(h => Clean(h.TextContent));

    [Fact]
    public void Every_active_account_shows_by_kind_with_its_owner_its_value_and_its_change_this_month()
    {
        Api.Answer("api/wealth", Family());

        var page = Open();

        // Two columns, each its own (#203); each card keeps its place for a phone's single one.
        Assert.Equal(["Disponible $ 9.600.000", "Inversiones $ 74.300.000", "Deudas -$ 10.000.000"], Kinds(page, 0));
        Assert.Equal(["Ahorro y fondos $ 30.000.000", "Bienes $ 230.000.000"], Kinds(page, 1));
        Assert.Equal(["order: 0", "order: 2", "order: 4", "order: 1", "order: 3"], page.FindAll(".wealth-column > div").Select(d => d.GetAttribute("style")));
        Assert.Equal(
            [
                "Cuenta de ahorros | Ana | $ 9.200.000 | + $ 800.000",
                "Efectivo | Familia | $ 400.000 | 0",
                "Fondora 2 cuentas | Ana, Luis | $ 35.800.000 | + $ 1.100.000", // a provider's accounts, then those with none
                "CDT | Familia | $ 38.500.000 | —", // nothing from before this month
                "Crédito del carro | Familia | -$ 10.000.000 | + $ 600.000", // owing less is net worth up
                "Fondo de emergencia · Fiducia | Familia | $ 30.000.000 | + $ 600.000", // one account at its provider: its own line
                "Apartamento | Familia | $ 230.000.000 | Jun 2026", // an asset: when its value was last set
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
        Api.Answer("api/wealth", new WealthResponse(0m, [Account("Vieja", AccountKind.Bank, 0m, 0m, archived: true)], NoReturns, [], [], []));

        var page = Open();

        Assert.Equal("Aún no hay cuentas en Patrimonio. Quien administra el presupuesto las agrega.", Clean(page.Find(".empty").TextContent));
        Assert.Empty(page.FindAll(".wealth-hero"));
    }

    [Fact]
    public void Without_a_month_before_it_shows_no_change_and_no_chart_for_one_month()
    {
        Api.Answer("api/wealth", new WealthResponse(9_200_000m, [Account("Cuenta", AccountKind.Bank, 9_200_000m, null)], NoReturns, [],
            [new NetWorthMonthResponse(new DateOnly(2026, 12, 1), 9_200_000m)], []));

        var page = Open();

        Assert.Equal("Lo que tienes − lo que debes", Text(page.Find(".wealth-hero"), ".wealth-changes"));
        Assert.Single(page.FindAll(".line-chart-point")); // one month: a point, no line
        Assert.Empty(page.FindAll(".line-chart-line"));
    }

    [Fact]
    public void Owing_more_than_the_family_has_and_the_odd_cases_read_plainly()
    {
        Api.Answer("api/wealth", new WealthResponse(-5_000_000m,
            [
                Account("Tarjeta", AccountKind.CreditCard, 2_000_000m, 1_500_000m, institution: "Banco", owner: Guid.CreateVersion7()), // a name not known
                Account("Préstamo", AccountKind.Debt, 3_000_000m, null, institution: "Banco"), // new this month: the group's change is unknown
                Account("Lote", AccountKind.Asset, 0m, null, latestOn: null) with { LatestOn = null }, // no value set yet
                Account("Casa", AccountKind.Asset, 0m, 0m, institution: "Notaría", latestOn: new DateOnly(2024, 6, 1)),
                Account("Pensión", AccountKind.Pension, 0m, 0m),
                Account("Finca", AccountKind.Asset, 0m, 0m, institution: "Notaría", latestOn: new DateOnly(2026, 12, 1)),
                Account("Bodega", AccountKind.Asset, 0m, null, institution: "Registro") with { LatestOn = null }, // never valued
                Account("Local", AccountKind.Asset, 0m, 0m, institution: "Registro", latestOn: new DateOnly(2026, 12, 1)),
            ],
            NoReturns, [], Months, []));

        var page = Open();

        Assert.Contains("danger", page.Find(".wealth-networth").ClassList);
        Assert.Equal(["Pensiones $ 0", "Bienes $ 0", "Deudas -$ 5.000.000"], page.FindAll(".wealth-composition-row").Select(r => Clean(r.TextContent))); // nothing held: no shares
        Assert.Equal(["Pensión | Familia | $ 0 | 0", "Banco 2 cuentas | —, Familia | -$ 5.000.000 | —", "Notaría 2 cuentas | Familia | $ 0 | Jun 2024", "Registro 2 cuentas | Familia | $ 0 | —", "Lote | Familia | $ 0 | —"],
            page.FindAll(".wealth-table tbody tr").Select(Row)); // a provider's assets: the least recent review
        page.FindAll(".wealth-group-toggle")[0].Click();
        Assert.Equal(["Tarjeta | — | -$ 2.000.000 | − $ 500.000", "Préstamo | Familia | -$ 3.000.000 | —"], page.FindAll(".wealth-account").Select(Row));
        Assert.Equal("down", Classes(page.FindAll(".wealth-account")[0], ".wealth-change"));
    }

    [Fact]
    public void A_small_debt_reads_less_than_1_percent()
    {
        Api.Answer("api/wealth", Wealth(Account("Cuenta", AccountKind.Bank, 300_000_000m, 300_000_000m), Account("Tarjeta", AccountKind.CreditCard, 500_000m, 500_000m)));

        var page = Open();

        Assert.Equal(["Disponible $ 300.000.000 · 100 %", "Deudas -$ 500.000 · < 1 %"], page.FindAll(".wealth-composition-row").Select(r => Clean(r.TextContent)));
    }

    [Fact]
    public void A_class_without_a_name_is_a_mistake()
    {
        var section = new BudgetManager.Ui.Wealth.WealthSection((BudgetManager.Domain.Wealth.AccountClass)99, 0m, null, 0m, []);

        Assert.Throws<InvalidOperationException>(() => section.Name);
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
        var tip = page.Find(".line-chart-tip");
        return (Text(tip, ".line-chart-tip-month"), Text(tip, ".line-chart-tip-value"), Text(tip, ".line-chart-tip-change"));
    }

    // ---- The tabs (#180)

    private const string Focus = "Blazor._internal.domWrapper.focus";
    private const string NoneFollowed = "Aún no hay cuentas que sigan su rentabilidad. Quien administra el presupuesto lo activa en cada cuenta.";

    [Fact]
    public void The_page_opens_on_resumen_and_inversiones_has_its_own_address()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();
        Assert.Equal(("true", "false"), Selected(page));

        Tab(page, "Inversiones").Click();

        page.WaitForAssertion(() => Assert.Equal(("false", "true"), Selected(page)));
        Assert.EndsWith("/wealth/investments", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
        Assert.Equal(NoneFollowed, Clean(page.Find(".empty").TextContent));
        Assert.Equal("wealth-tab-investments", page.Find("[role=tabpanel]").GetAttribute("aria-labelledby"));
        Assert.Single(Api.To("api/wealth")); // the same page: nothing loaded again
        Tab(page, "Resumen").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".wealth-hero")));
    }

    [Theory]
    [InlineData("/wealth/investments")]
    [InlineData("/Wealth/Investments")] // routes match whatever the capitals: so does the tab
    public void Its_address_opens_on_inversiones_and_clicking_the_tab_shown_changes_nothing(string address)
    {
        Api.Answer("api/wealth", Family());
        var page = Open(address);
        var shown = Services.GetRequiredService<NavigationManager>().Uri;

        Tab(page, "Inversiones").Click();

        Assert.Equal(("false", "true"), Selected(page));
        Assert.Equal(shown, Services.GetRequiredService<NavigationManager>().Uri);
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
        Api.Answer("api/wealth", Family());
        var page = Open();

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
    public void Coming_back_to_inversiones_opens_a_new_page_on_it()
    {
        Api.Answer("api/wealth", Family());
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[role=tablist]")));
        navigation.NavigateTo("/wealth/investments");

        page.WaitForAssertion(() => Assert.Equal(("false", "true"), Selected(page)));
        Assert.Equal(2, Api.To("api/wealth").Count());
    }

    private static (string?, string?) Selected(IRenderedComponent<Routes> page) =>
        (Tab(page, "Resumen").GetAttribute("aria-selected"), Tab(page, "Inversiones").GetAttribute("aria-selected"));

    private static AngleSharp.Dom.IElement Tab(IRenderedComponent<Routes> page, string name) =>
        page.FindAll("[role=tab]").Single(t => t.TextContent.Trim() == name);

    private static void Period(IRenderedComponent<Routes> page, string text) =>
        page.FindAll(".wealth-periods .mud-radio").Single(r => r.TextContent.Trim() == text).QuerySelector("input")!.Click();

    private static string Chosen(IRenderedComponent<Routes> page) =>
        page.FindAll(".wealth-periods .mud-radio").Single(r => ((AngleSharp.Html.Dom.IHtmlInputElement)r.QuerySelector("input")!).IsChecked).TextContent.Trim();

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
