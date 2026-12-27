using System.Net;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>Inicio, the monthly view (#26). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class OverviewPageTests : UiTestContext
{
    private static readonly DateOnly October = new(2026, 10, 1);
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);

    private static readonly CategoryOverviewResponse Home = Category("Hogar", target: 2_982_000m, carryIn: 130_000m, spent: 2_700_000m,
        Concept("Vivienda", 2_700_000m, ("Arriendo", 2_500_000m), ("Servicios", 200_000m)));
    private static readonly CategoryOverviewResponse Food = Category("Comida", target: 2_556_000m, carryIn: -20_000m, spent: 2_592_000m,
        Concept("Mercado", 2_592_000m, ("Supermercado", 2_592_000m)));
    private static readonly CategoryOverviewResponse Savings = Category("Ahorro", target: 0m, carryIn: 0m, spent: 0m) with { Share = 0.3m };
    private static readonly CategoryOverviewResponse Old = Category("Viejo", target: 0m, carryIn: 20_000m, spent: 0m) with { Archived = true, Share = 0m };

    public OverviewPageTests()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 8_520_000m, [Home, Food, Savings, Old]));
        Api.Answer("api/overview/2026-11", new MonthOverviewResponse(November, October, 7_000_000m, [Home]));
    }

    [Fact]
    public void The_month_shows_what_it_has_and_how_its_spending_goes_on_wide_screens()
    {
        var page = Open();

        Assert.Equal("Hola, Ana", page.Find("h1").TextContent);
        Assert.Equal("Diciembre de 2026", page.Find(".screen-header .month").TextContent); // in the header
        var cards = page.Find(".overview-cards");
        Assert.Equal("$ 5.668.000", Text(cards, ".overview-available")); // every category listed, the archived one's balance too
        Assert.Equal("Ingresos $ 8.520.000 · traías $ 130.000 de noviembre de 2026", Text(cards, ".overview-income"));
        Assert.Null(cards.QuerySelector(".overview-share")); // all of the income is given to categories
        Assert.Equal("$ 376.000", Text(cards, ".overview-remaining"));
        Assert.Equal("Gastado $ 5.292.000 de $ 5.668.000 · 93 %", Text(cards, ".overview-month-spent"));
        Assert.Equal("1 categoría excedida", Text(cards, ".overview-overspent-count"));
        Assert.Equal("width: 93.37%", cards.QuerySelector(".meter-fill")!.GetAttribute("style")); // drawn; the caption says it
        Assert.Contains("success", cards.QuerySelector(".overview-remaining")!.ClassList);
        Assert.Contains("danger", cards.QuerySelector(".overview-overspent-count")!.ClassList);
        Assert.Empty(cards.QuerySelectorAll(".overview-funds, .overview-saved")); // no funds nor savings this month
    }

    [Fact]
    public void Funds_and_savings_have_their_own_cards_and_stay_out_of_the_month_s_spending()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 1_000_000m,
        [
            Category("Comida", target: 400_000m, carryIn: 0m, spent: 300_000m) with { Share = 0.4m },
            Category("Viajes", target: 200_000m, carryIn: 1_000_000m, spent: 500_000m) with { Kind = CategoryKind.Fund, Share = 0.2m },
            Category("Lujos", target: 100_000m, carryIn: 0m, spent: 0m) with { Kind = CategoryKind.Fund, Share = 0.1m },
            Category("Ahorros", target: 200_000m, carryIn: 0m, spent: 150_000m) with { Kind = CategoryKind.Savings, Share = 0.2m },
        ]));

        var page = Open();
        var cards = page.Find(".overview-cards");

        Assert.Equal("$ 1.900.000", Text(cards, ".overview-available"));
        Assert.Equal("Los porcentajes suman 90 %, no 100 %.", Text(cards, ".overview-share"));
        Assert.Equal("$ 100.000", Text(cards, ".overview-remaining")); // «Del mes» only
        Assert.Equal("Gastado $ 300.000 de $ 400.000 · 75 %", Text(cards, ".overview-month-spent"));
        Assert.Equal("$ 800.000", Text(cards, ".overview-funds")); // what Viajes and Lujos have
        Assert.Equal("Gastado este mes $ 500.000", Text(cards, ".overview-funds-spent"));
        Assert.Equal("$ 150.000", Text(cards, ".overview-saved"));
        Assert.Equal("de $ 200.000 de meta", Text(cards, ".overview-saved-target"));
        Assert.Equal(["width: 75%", "width: 75%"], cards.QuerySelectorAll(".meter-fill").Select(m => m.GetAttribute("style")));
        var hero = page.Find(".overview-hero");
        Assert.Equal("Te quedan para gastos del mes", Text(hero, ".stat-label"));
        Assert.Equal("$ 100.000", Text(hero, ".overview-remaining"));
        Assert.Equal("de $ 400.000 disponible", Text(hero, ".overview-available"));
        Assert.Equal("$ 300.000", Text(hero, ".overview-hero-spent"));
    }

    [Theory]
    [InlineData("-0.25", "Te quedan $ 0", "100 %", false)] // less than half a peso under: all spent, as shown
    [InlineData("0.4", "Te quedan $ 0", "100 %", false)]   // less than half a peso over: no money owed, never past 100 %
    [InlineData("0.5", "Excedido por $ 1", "101 %", true)] // shows as a peso over: overspent, in red
    public void Overspent_starts_where_it_shows_as_a_peso(string over, string headline, string used, bool red)
    {
        var amount = decimal.Parse(over, System.Globalization.CultureInfo.InvariantCulture);
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
            [Category("Comida", target: 100_000m, carryIn: 0m, spent: 100_000m + amount)]));

        var page = Open();

        Assert.Equal([headline], Texts(page, ".overview-wide .overview-headline"));
        Assert.Equal([used], Texts(page, ".overview-wide .overview-used"));
        Assert.Equal(red, page.Find(".overview-cards .overview-remaining").ClassList.Contains("danger"));
        Assert.Equal(red, page.Find(".overview-hero .overview-remaining").ClassList.Contains("danger"));
    }

    [Fact]
    public void A_savings_goal_short_by_less_than_half_a_peso_is_met_as_shown()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
            [Category("Ahorros", target: 532_793.13m, carryIn: 0m, spent: 532_793m) with { Kind = CategoryKind.Savings }]));

        var page = Open();

        Assert.Equal(["Meta cumplida"], Texts(page, ".overview-wide .status-tag"));
        Assert.Equal(["100 %"], Texts(page, ".overview-wide .overview-used"));
        Assert.Equal("$ 0", Texts(page, ".overview-panel-stat strong")[2]); // «Te falta»
    }

    [Fact]
    public void Shares_past_100_percent_say_so_as_presupuesto_does()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
            [Category("Comida", target: 0m, carryIn: 0m, spent: 0m) with { Share = 0.6m }, Category("Hogar", target: 0m, carryIn: 0m, spent: 0m) with { Share = 0.5m }]));

        var page = Open();

        Assert.Equal("Los porcentajes suman 110 %, no 100 %.", Text(page.Find(".overview-cards"), ".overview-share"));
    }

    [Fact]
    public void Less_than_half_a_peso_short_is_no_money_owed()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
            [Category("Ahorros", target: 0m, carryIn: -0.12m, spent: 0m)]));

        var page = Open();

        Assert.Equal(["Sin gastos"], Texts(page, ".overview-wide .status-tag")); // not «Excedido»
        Assert.Equal(["Te quedan $ 0"], Texts(page, ".overview-wide .overview-headline"));
        Assert.Equal("width: 0%", page.Find(".overview-wide .overview-meter-row .meter-fill").GetAttribute("style")); // nothing spent, nothing owed
        Assert.Contains("success", page.Find(".overview-cards .overview-remaining").ClassList);
        Assert.Equal("Ninguna categoría excedida", Text(page.Find(".overview-cards"), ".overview-overspent-count"));
    }

    [Fact]
    public void The_month_shows_in_one_card_on_phones_with_the_overspent_named()
    {
        var page = Open();

        var hero = page.Find(".overview-hero");
        Assert.Equal("$ 376.000", Text(hero, ".overview-remaining"));
        Assert.Equal("de $ 5.668.000 disponible", Text(hero, ".overview-available"));
        Assert.Equal("$ 8.520.000", Text(hero, ".overview-income"));
        Assert.Equal("Gastado · 93 %", Spaces(hero.QuerySelectorAll(".hero-insets span")[1].TextContent));
        Assert.Equal("1 categoría excedida: Comida", Spaces(page.Find(".overview-overspent").TextContent.Trim()));
    }

    [Theory]
    [InlineData(new[] { "Comida", "Hogar" }, "2 categorías excedidas: Comida y Hogar")]
    [InlineData(new[] { "Comida", "Hogar", "Ocio" }, "3 categorías excedidas: Comida, Hogar y Ocio")]
    public void The_banner_names_every_overspent_category(string[] names, string text)
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m, [.. names.Select(n => Category(n, target: 100m, carryIn: 0m, spent: 200m))]));

        var page = Open();

        Assert.Equal(text, Spaces(page.Find(".overview-overspent").TextContent.Trim()));
        Assert.Equal($"{names.Length} categorías excedidas", Text(page.Find(".overview-cards"), ".overview-overspent-count"));
    }

    [Fact]
    public void A_savings_category_that_meets_its_target_is_a_goal_met_not_overspent()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 1_000_000m,
        [
            Category("Ahorros", target: 500_000m, carryIn: 0m, spent: 600_000m) with { Kind = CategoryKind.Savings },
            Category("Ocio", target: 100_000m, carryIn: 0m, spent: 40_000m),
        ]));

        var page = Open();

        Assert.Equal(["Meta cumplida", "En curso"], Texts(page, ".overview-wide .status-tag"));
        Assert.Equal(["Ahorrado $ 600.000", "Te quedan $ 60.000"], Texts(page, ".overview-wide .overview-headline"));
        Assert.Equal(["120 %", "40 %"], Texts(page, ".overview-wide .overview-used")); // put away more than its target
        Assert.Equal("$ 0", Texts(page, ".overview-panel-stat strong")[2]); // nothing missing for its goal
        Assert.Contains("status-goal-met", page.Find(".overview-wide .status-tag").ClassList);
        Assert.Equal("Ninguna categoría excedida", Text(page.Find(".overview-cards"), ".overview-overspent-count"));
        Assert.Empty(page.FindAll(".overview-overspent"));
    }

    [Fact]
    public void A_savings_card_always_says_what_it_put_away_whatever_its_balance()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 1_000_000m,
        [
            Category("Ahorros", target: 500_000m, carryIn: -200_000m, spent: 0m) with { Kind = CategoryKind.Savings },  // came in short, nothing yet
            Category("Fondo", target: 500_000m, carryIn: -200_000m, spent: 400_000m) with { Kind = CategoryKind.Savings }, // more than available, below its target
        ]));

        var page = Open();

        Assert.Equal(["Sin gastos", "En curso"], Texts(page, ".overview-wide .status-tag"));
        Assert.Equal(["Ahorrado $ 0", "Ahorrado $ 400.000"], Texts(page, ".overview-wide .overview-headline"));
        Assert.Equal(["0 %", "80 %"], Texts(page, ".overview-wide .overview-used")); // of its target, not of what was available
        Assert.Equal(["width: 0%", "width: 80%"], page.FindAll(".overview-wide .overview-meter-row .meter-fill").Select(b => b.GetAttribute("style")));
        Assert.Equal(["Ahorrado $ 0 de $ 500.000", "Ahorrado $ 400.000 de $ 500.000"], Texts(page, ".overview-wide .overview-spent"));
        Assert.Equal(["Meta", "Ahorrado", "Te falta"], Texts(page, ".overview-panel-stat span"));
        Assert.Equal(["$ 500.000", "$ 0", "$ 500.000"], Texts(page, ".overview-panel-stat strong"));
    }

    [Fact]
    public void A_fund_says_what_it_has_is_never_near_its_limit_and_is_overspent_only_past_what_it_has()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 1_000_000m,
        [
            Category("Viajes", target: 100_000m, carryIn: 900_000m, spent: 920_000m) with { Kind = CategoryKind.Fund },  // 92 % of what it built up
            Category("Lujos", target: 100_000m, carryIn: 0m, spent: 150_000m) with { Kind = CategoryKind.Fund },     // more than it has
        ]));

        var page = Open();

        Assert.Equal(["En curso", "Excedido"], Texts(page, ".overview-wide .status-tag"));
        Assert.Equal(["En el fondo $ 80.000", "Excedido por $ 50.000"], Texts(page, ".overview-wide .overview-headline"));
        Assert.Equal(["Meta", "Gastado", "En el fondo"], Texts(page, ".overview-panel-stat span"));
        Assert.Equal("1 categoría excedida", Text(page.Find(".overview-cards"), ".overview-overspent-count"));
    }

    [Fact]
    public void A_month_overspent_in_all_shows_what_is_left_in_red()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m, [Food]));

        var page = Open();

        Assert.Equal("-$ 56.000", Text(page.Find(".overview-cards"), ".overview-remaining"));
        Assert.Contains("danger", page.Find(".overview-cards .overview-remaining").ClassList);
        Assert.Contains("danger", page.Find(".overview-hero .overview-remaining").ClassList);
        Assert.Equal("width: 100%", page.Find(".overview-cards .meter-fill").GetAttribute("style")); // as a card's: full once overspent
    }

    [Fact]
    public void Each_card_shows_its_status_what_is_left_or_overspent_its_target_and_what_was_spent()
    {
        var page = Open();

        Assert.Equal(["Hogar", "Comida", "Ahorro"], Texts(page, ".overview-wide .active .overview-name"));
        Assert.Equal(["Casi al límite", "Excedido", "Sin gastos"], Texts(page, ".overview-wide .active .status-tag"));
        Assert.Equal(["Te quedan $ 412.000", "Excedido por $ 56.000", "Te quedan $ 0"], Texts(page, ".overview-wide .active .overview-headline"));
        Assert.Equal("Meta $ 2.982.000 · traía $ 130.000", Spaces(page.FindAll(".overview-wide .overview-target")[0].TextContent));
        Assert.Equal("Gastado $ 2.700.000 de $ 3.112.000", Spaces(page.FindAll(".overview-wide .overview-spent")[0].TextContent));
        Assert.Equal(["86 %", "103 %", ""], Texts(page, ".overview-wide .active .overview-used"));
        Assert.Equal("--swatch: #5BD46A", page.Find(".overview-wide .category-dot").GetAttribute("style"));
        Assert.Equal(["Hogar", "Comida", "Ahorro", "Viejo"], Texts(page, ".overview-narrow .overview-name")); // the same cards on phones
    }

    [Fact]
    public void The_bar_is_full_once_all_was_spent_or_overspent_and_empty_when_nothing_was()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
        [
            Category("Comida", target: 0m, carryIn: 0m, spent: 10_000m),     // nothing available, something spent
            Savings,                                                         // nothing available, nothing spent
            Food,                                                            // overspent
            Category("Hogar", target: 0m, carryIn: -50_000m, spent: 0m),    // the 1st, before any income: carried in overspent
            Category("Ocio", target: 100_000m, carryIn: 0m, spent: 40_000m), // part used
            Category("Salud", target: 100_000m, carryIn: 0m, spent: -30_000m), // refunds outweigh spending
            Category("Viajes", target: 0m, carryIn: -50_000m, spent: -60_000m), // nothing available, back above 0 by refunds
        ]));

        var page = Open();

        Assert.Equal(["width: 100%", "width: 0%", "width: 100%", "width: 100%", "width: 40%", "width: 0%", "width: 0%"],
            page.FindAll(".overview-wide .overview-meter-row .meter-fill").Select(b => b.GetAttribute("style")));
        Assert.All(page.FindAll(".overview-meter-row .meter"), b => Assert.Equal("true", b.GetAttribute("aria-hidden"))); // the percentage beside it says it
    }

    [Theory]
    [InlineData("995000", "99 %")]     // money left: never 100 %
    [InlineData("1000000", "100 %")]
    [InlineData("1004000", "101 %")]   // overspent: never 100 %
    [InlineData("-500000", "")]        // refunds outweigh spending: no percentage
    [InlineData("0", "0 %")]
    public void The_percentage_rounds_toward_what_is_left(string spent, string shown)
    {
        var amount = decimal.Parse(spent, System.Globalization.CultureInfo.InvariantCulture);
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m, [Category("Comida", target: 1_000_000m, carryIn: 0m, spent: amount)]));

        var page = Open();

        Assert.Equal(shown, Spaces(page.Find(".overview-wide .overview-used").TextContent));
        var month = Text(page.Find(".overview-cards"), ".overview-month-spent"); // the month's, the same way
        if (shown == "")
        {
            Assert.DoesNotContain(" · ", month, StringComparison.Ordinal);
        }
        else
        {
            Assert.EndsWith($" · {shown}", month, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_month_the_budget_starts_shows_its_categories()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, December, 8_520_000m, [Home]));

        var page = Open();

        Assert.Equal(["Hogar"], Texts(page, ".overview-wide .overview-name"));
        Assert.Empty(page.FindAll(".empty"));
        Assert.Equal("Ingresos $ 8.520.000 · saldo inicial $ 130.000", Text(page.Find(".overview-cards"), ".overview-income")); // what it brought is its opening balance
    }

    [Fact]
    public void A_month_in_the_budget_with_nothing_listed_says_so()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m, []));

        var page = Open();

        Assert.Equal("Nada planeado ni gastado este mes.", page.Find(".empty").TextContent);
        Assert.Empty(page.FindAll(".overview-wide, .overview-narrow"));
        Assert.Equal("$ 0", Text(page.Find(".overview-cards"), ".overview-available"));
    }

    [Fact]
    public void Archived_categories_with_a_balance_come_after_under_their_own_heading()
    {
        var page = Open();

        Assert.Equal(["Archivadas", "Archivadas"], Texts(page, ".overview-archived-heading")); // wide screens and phones
        Assert.Equal(["Viejo"], Texts(page, ".overview-wide .archived .overview-name"));
    }

    [Fact]
    public void Without_archived_categories_there_is_no_heading_for_them()
    {
        var page = Open();

        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".overview-archived-heading"));
    }

    // ---- Where a category went: a panel on wide screens, an accordion on phones

    [Fact]
    public void On_wide_screens_the_panel_shows_the_first_category_until_another_is_picked()
    {
        var page = Open();

        Assert.Equal("Hogar", page.Find("#category-panel-name").TextContent);
        Assert.Equal(["Meta", "Gastado", "Te quedan"], Texts(page, ".overview-panel-stat span"));
        Assert.Equal(["$ 2.982.000", "$ 2.700.000", "$ 412.000"], Texts(page, ".overview-panel-stat strong"));
        Assert.Equal(["true", "false", "false", "false"], page.FindAll(".overview-wide button.overview-card").Select(b => b.GetAttribute("aria-pressed")));
        Assert.Equal(["Vivienda"], Texts(page, "#category-panel .breakdown-concept-name"));

        page.FindAll(".overview-wide button.overview-card")[1].Click();

        page.WaitForAssertion(() => Assert.Equal("Comida", page.Find("#category-panel-name").TextContent));
        Assert.Equal(["Meta", "Gastado", "Excedido por"], Texts(page, ".overview-panel-stat span"));
        Assert.Equal(["$ 2.556.000", "$ 2.592.000", "$ 56.000"], Texts(page, ".overview-panel-stat strong"));
        Assert.Contains("status-over", page.Find("#category-panel").ClassList); // its figure in red
        Assert.Equal(["false", "true", "false", "false"], page.FindAll(".overview-wide button.overview-card").Select(b => b.GetAttribute("aria-pressed")));
        Assert.Contains("selected", page.FindAll(".overview-wide button.overview-card")[1].ClassList);
    }

    [Fact]
    public void Ver_movimientos_opens_movimientos_on_the_month_with_only_that_category()
    {
        var page = Open();

        Assert.Equal("Ver movimientos de Hogar", page.Find("#category-panel .overview-link").TextContent);
        Assert.Equal($"movements?mes=2026-12&categoria={Home.CategoryId}", page.Find("#category-panel .overview-link").GetAttribute("href"));
        Toggles(page)[1].Click(); // on phones, inside the open card
        page.WaitForAssertion(() => Assert.Equal($"movements?mes=2026-12&categoria={Food.CategoryId}",
            page.Find(".overview-narrow .overview-detail .overview-link").GetAttribute("href")));
    }

    [Fact]
    public void A_category_picked_and_then_gone_gives_the_panel_back_to_the_first()
    {
        var page = Open();
        page.FindAll(".overview-wide button.overview-card")[1].Click(); // Comida

        Arrow(page, "Mes anterior"); // November lists only Hogar

        page.WaitForAssertion(() => Assert.Equal("Hogar", page.Find("#category-panel-name").TextContent));
        Arrow(page, "Mes siguiente");
        page.WaitForAssertion(() => Assert.Equal("Comida", page.Find("#category-panel-name").TextContent)); // still the one picked
    }

    [Fact]
    public void Where_it_went_marks_an_archived_concept_or_rubro() // #155: as Categorías, Presupuesto and Resumen do
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
        [
            Category("Hogar", target: 500_000m, carryIn: 0m, spent: 130_000m,
                Concept("Aseo", 100_000m) with { Rubros = [Rubro("Jabón", 30_000m), Rubro("Escobas", 70_000m, archived: true)] },
                Concept("Velas", 30_000m, ("Velas", 30_000m)) with { Archived = true }),
        ]));

        var panel = Open().Find("#category-panel");

        Assert.Equal(["Aseo", "Velas Archivado"], Texts(panel, ".breakdown-concept-name"));
        Assert.Equal(["Escobas Archivado", "Jabón", "Velas"], Texts(panel, ".breakdown-rubro-name"));
        Assert.Equal(2, panel.QuerySelectorAll(".archived-chip").Length);
    }

    [Fact]
    public void Where_it_went_lists_concepts_and_rubros_from_most_to_least_spent_with_their_share()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
        [
            Category("Hogar", target: 500_000m, carryIn: 0m, spent: 381_000m,
                Concept("Aseo", 100_000m, ("Jabón", 30_000m), ("Escobas", 70_000m)),
                Concept("Arreglos", -20_000m, ("Plomero", -20_000m)), // a refund
                Concept("Vivienda", 300_000m, ("Arriendo", 300_000m)),
                Concept("Velas", 1_000m, ("Velas", 1_000m))),
        ]));

        var page = Open();
        var panel = page.Find("#category-panel");

        Assert.Equal("¿En qué se fue?", Text(panel, ".breakdown-heading"));
        Assert.Equal(["Vivienda", "Aseo", "Velas", "Arreglos"], Texts(panel, ".breakdown-concept-name"));
        Assert.Equal(["74,8 %", "24,9 %", "0,2 %", ""], Texts(panel, ".breakdown-share")); // of what was spent, as the bar: none for a refund
        Assert.Equal(["$ 300.000", "$ 100.000", "$ 1.000", "-$ 20.000"], Texts(panel, ".breakdown-concept-spent"));
        Assert.Equal(["Arriendo", "Escobas", "Jabón", "Velas", "Plomero"], Texts(panel, ".breakdown-rubro-name"));
        Assert.Equal(
            ["--swatch: var(--series-1); flex-grow: 74.813", "--swatch: var(--series-2); flex-grow: 24.938", "--swatch: var(--series-3); flex-grow: 0.8"], // at least 0.8 %, a refund none
            panel.QuerySelectorAll(".composition-segment").Select(s => s.GetAttribute("style")));
        Assert.Equal("true", panel.QuerySelector(".composition-bar")!.GetAttribute("aria-hidden"));
        Assert.Equal(["Vivienda: $ 300.000 · 74,8 %", "Aseo: $ 100.000 · 24,9 %", "Velas: $ 1.000 · 0,2 %"],
            panel.QuerySelectorAll(".composition-segment").Select(s => Spaces(s.GetAttribute("title")!))); // on hover
        Assert.Equal("--swatch: var(--series-4)", panel.QuerySelectorAll(".breakdown-dot")[3].GetAttribute("style"));
    }

    [Fact]
    public void Concepts_past_the_seventh_take_the_breakdown_colours_again_and_refunds_alone_draw_no_bar()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m,
        [
            Category("Hogar", target: 0m, carryIn: 0m, spent: -8_000m,
                [.. Enumerable.Range(1, 8).Select(i => Concept($"C{i}", -1_000m * i, ($"R{i}", -1_000m * i)))]),
        ]));

        var page = Open();
        var panel = page.Find("#category-panel");

        Assert.Empty(panel.QuerySelectorAll(".composition-bar"));
        Assert.Equal("--swatch: var(--series-1)", panel.QuerySelectorAll(".breakdown-dot")[7].GetAttribute("style"));
        Assert.All(Texts(panel, ".breakdown-share"), share => Assert.Equal("", share));
    }

    [Fact]
    public void A_category_with_nothing_spent_says_so_in_the_panel()
    {
        var page = Open();

        page.FindAll(".overview-wide button.overview-card")[2].Click();

        page.WaitForAssertion(() => Assert.Equal("Nada gastado este mes.", page.Find("#category-panel .breakdown-empty").TextContent));
    }

    [Fact]
    public void On_phones_a_tapped_card_opens_where_it_went_one_at_a_time()
    {
        var page = Open();
        Assert.Empty(page.FindAll(".overview-narrow .overview-detail")); // none open at first
        Assert.All(Toggles(page), t => Assert.Equal("false", t.GetAttribute("aria-expanded")));

        Toggles(page)[0].Click();
        page.WaitForAssertion(() => Assert.Equal(["Vivienda"], Texts(page, ".overview-narrow .overview-detail .breakdown-concept-name")));
        Assert.Equal(["true", "false", "false", "false"], Toggles(page).Select(t => t.GetAttribute("aria-expanded")));

        Toggles(page)[1].Click();
        page.WaitForAssertion(() => Assert.Equal(["Mercado"], Texts(page, ".overview-narrow .overview-detail .breakdown-concept-name")));
        Assert.Equal(["false", "true", "false", "false"], Toggles(page).Select(t => t.GetAttribute("aria-expanded")));

        Toggles(page)[1].Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".overview-narrow .overview-detail")));
    }

    [Fact]
    public void On_phones_an_open_card_stays_open_for_its_category_across_months()
    {
        var page = Open();
        Toggles(page)[1].Click(); // Comida
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".overview-narrow .overview-detail")));

        Arrow(page, "Mes anterior"); // November lists only Hogar: nothing open
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".overview-narrow .overview-detail"));
        Arrow(page, "Mes siguiente");

        page.WaitForAssertion(() => Assert.Equal(["Mercado"], Texts(page, ".overview-narrow .overview-detail .breakdown-concept-name")));
    }

    [Fact]
    public void Nuevo_movimiento_is_for_wide_screens()
    {
        var page = Open();

        Assert.Contains("wide-only", page.Find(".new-movement").ClassList); // phones have the "+" below; MovementsPageTests opens it
    }

    [Fact]
    public void A_month_before_the_budget_starts_says_when_it_starts()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, new(2027, 1, 1), 100m, []));

        var page = Open();

        Assert.Equal("El presupuesto empieza en enero de 2027.", page.Find(".empty").TextContent);
        Assert.Equal("$ 100", Spaces(page.Find(".income").TextContent)); // only the month's income
        Assert.Empty(page.FindAll(".overview-card, .overview-cards"));
    }

    [Theory]
    [InlineData(MemberRole.Admin, "Todavía no hay un presupuesto. Créalo en «Presupuesto»: desde ese mes verás aquí lo planeado, lo gastado y lo que queda.")]
    [InlineData(MemberRole.Member, "Todavía no hay un presupuesto. Cuando quien lo administra lo cree, verás aquí lo planeado, lo gastado y lo que queda.")]
    public void Without_a_budget_the_screen_says_how_it_starts(MemberRole role, string text)
    {
        Api.Answer("api/me", Member with { Role = role });
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, null, 0m, []));

        var page = Open();

        Assert.Equal(text, page.Find(".empty").TextContent);
    }

    [Fact]
    public void A_month_that_cannot_be_loaded_offers_to_retry_and_the_screen_reloads_on_return()
    {
        Api.FailOnce("api/overview/2026-12", HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar el resumen del mes.", page.Markup, StringComparison.Ordinal));

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".overview-card")));
        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());

        page.WaitForAssertion(() => Assert.Equal(3, Api.To("api/overview/2026-12").Count()));
    }

    [Fact]
    public void A_month_that_cannot_be_loaded_keeps_the_one_shown_and_the_arrows_move_from_it()
    {
        var page = Open();
        Api.FailOnce("api/overview/2026-11", HttpStatusCode.InternalServerError);

        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Arrow(page, "Mes anterior"); // November again, not October

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    private static CategoryOverviewResponse Category(string name, decimal target, decimal carryIn, decimal spent, params ConceptSpentResponse[] concepts) =>
        new(Guid.CreateVersion7(), name, false, 0.35m, target, carryIn, target + carryIn, spent, target + carryIn - spent, concepts, "#5BD46A", CategoryKind.Spending);

    private static string Text(AngleSharp.Dom.IElement scope, string selector) => Spaces(scope.QuerySelector(selector)!.TextContent.Trim());

    private static List<string> Texts(AngleSharp.Dom.IParentNode scope, string selector) => [.. scope.QuerySelectorAll(selector).Select(e => Clean(e.TextContent))];

    private static List<string> Texts(IRenderedComponent<Routes> page, string selector) => [.. page.FindAll(selector).Select(e => Clean(e.TextContent))];

    private static IReadOnlyList<AngleSharp.Dom.IElement> Toggles(IRenderedComponent<Routes> page) => page.FindAll(".overview-narrow .overview-card-toggle");

    private static ConceptSpentResponse Concept(string name, decimal spent, params (string Name, decimal Spent)[] rubros) =>
        new(Guid.CreateVersion7(), name, Archived: false, spent, [.. rubros.Select(r => Rubro(r.Name, r.Spent))]);

    private static RubroSpentResponse Rubro(string name, decimal spent, bool archived = false) => new(Guid.CreateVersion7(), name, archived, spent);


    [Fact]
    public void An_address_with_a_month_opens_on_it() // MonthScreen (#91): the rest of the address rules are in MonthScreenTests
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/?mes=2026-11");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        page.WaitForAssertion(() => Assert.NotEmpty(Api.To("api/overview/2026-11"))); // and that month is the one asked for
    }

    [Fact]
    public void While_the_first_month_loads_the_header_names_it_and_its_arrows_move()
    {
        var release = Api.Hold("api/overview/2026-12");
        var page = Navigate();

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".screen-header .month").TextContent));
        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.NotEmpty(Api.To("api/overview/2026-11"))); // works before anything loaded
        release.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".screen-header .month").TextContent));
    }

    [Fact]
    public void After_a_failed_first_load_the_header_s_arrows_load_another_month()
    {
        Api.FailOnce("api/overview/2026-12", HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("Reintentar", page.Markup, StringComparison.Ordinal));

        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.NotEmpty(Api.To("api/overview/2026-11")));
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".screen-header .month").TextContent));
    }

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".overview-cards, .empty"))); // the month loaded, not just the header
        return page;
    }

    private static void Arrow(IRenderedComponent<Routes> page, string label) => page.Find($"button[aria-label='{label}']").Click();
}
