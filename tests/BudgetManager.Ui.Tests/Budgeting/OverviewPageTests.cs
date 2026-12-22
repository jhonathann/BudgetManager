using System.Net;
using BudgetManager.Contracts.Budgeting;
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
    private static readonly CategoryOverviewResponse Savings = Category("Ahorro", target: 0m, carryIn: 0m, spent: 0m);
    private static readonly CategoryOverviewResponse Old = Category("Viejo", target: 0m, carryIn: 20_000m, spent: 0m) with { Archived = true };

    public OverviewPageTests()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 8_520_000m, [Home, Food, Savings, Old]));
        Api.Answer("api/overview/2026-11", new MonthOverviewResponse(November, October, 7_000_000m, [Home]));
    }

    [Fact]
    public void Everyone_sees_this_months_categories_with_what_is_left()
    {
        var page = Open();

        Assert.Equal("Hola, Ana", page.Find("h1").TextContent);
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Assert.Equal("$ 8.520.000", Spaces(page.Find(".income").TextContent));
        Assert.Equal(["Hogar", "Comida", "Ahorro"], page.FindAll(".categories .category-name").Select(e => e.TextContent));
        Assert.Equal(["Quedan $ 412.000", "Quedan -$ 56.000", "Quedan $ 0"], page.FindAll(".categories .remaining").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["Quedan -$ 56.000"], page.FindAll(".remaining.overspent").Select(e => Spaces(e.TextContent)));
        Assert.Equal("Meta $ 2.982.000 · traía $ 130.000", Spaces(page.FindAll(".target")[0].TextContent));
        Assert.Equal("Gastado $ 2.700.000 de $ 3.112.000", Spaces(page.FindAll(".spent")[0].TextContent));
        Assert.Equal(["86 %", "103 %", ""], page.FindAll(".categories .used").Select(e => Spaces(e.TextContent)));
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

        Assert.Equal(["100", "0", "100", "100", "40", "0", "0"], page.FindAll(".used-bar").Select(b => b.GetAttribute("aria-valuenow")));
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

        Assert.Equal(shown, Spaces(page.Find(".used").TextContent));
    }

    [Fact]
    public void The_month_the_budget_starts_shows_its_categories()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, December, 8_520_000m, [Home]));

        var page = Open();

        Assert.Equal(["Hogar"], page.FindAll(".category-name").Select(e => e.TextContent));
        Assert.Empty(page.FindAll(".empty"));
    }

    [Fact]
    public void A_month_in_the_budget_with_nothing_listed_says_so()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, October, 0m, []));

        var page = Open();

        Assert.Equal("Nada planeado ni gastado este mes.", page.Find(".empty").TextContent);
    }

    [Fact]
    public void Archived_categories_with_a_balance_come_after_under_their_own_heading()
    {
        var page = Open();

        Assert.Equal("Archivadas", page.Find(".archived-heading").TextContent);
        Assert.Equal(["Viejo"], page.FindAll(".archived .category-name").Select(e => e.TextContent));
    }

    [Fact]
    public void Without_archived_categories_there_is_no_heading_for_them()
    {
        var page = Open();

        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".archived-heading"));
    }

    [Fact]
    public void Tapping_a_category_shows_where_it_was_spent()
    {
        var page = Open();

        page.FindAll(".category .mud-expand-panel-header")[0].Click();

        page.WaitForAssertion(() => Assert.Equal(["Vivienda"], page.FindAll(".mud-panel-expanded .concept-name").Select(e => e.TextContent)));
        Assert.Equal(["$ 2.700.000"], page.FindAll(".mud-panel-expanded .concept-spent").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["Arriendo", "Servicios"], page.FindAll(".mud-panel-expanded .rubro-name").Select(e => e.TextContent));
        Assert.Equal(["$ 2.500.000", "$ 200.000"], page.FindAll(".mud-panel-expanded .rubro-spent").Select(e => Spaces(e.TextContent)));
    }

    [Fact]
    public void A_category_with_nothing_spent_says_so_when_opened()
    {
        var page = Open();

        page.FindAll(".category .mud-expand-panel-header")[2].Click();

        page.WaitForAssertion(() => Assert.Equal("Nada gastado este mes.", page.Find(".mud-panel-expanded .nothing-spent").TextContent));
    }

    [Fact]
    public void A_month_before_the_budget_starts_says_when_it_starts()
    {
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, new(2027, 1, 1), 100m, []));

        var page = Open();

        Assert.Equal("El presupuesto empieza en enero de 2027.", page.Find(".empty").TextContent);
        Assert.Empty(page.FindAll(".category"));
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
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".category")));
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
        new(Guid.CreateVersion7(), name, false, 0.35m, target, carryIn, target + carryIn, spent, target + carryIn - spent, concepts);

    private static ConceptSpentResponse Concept(string name, decimal spent, params (string Name, decimal Spent)[] rubros) =>
        new(Guid.CreateVersion7(), name, spent, [.. rubros.Select(r => new RubroSpentResponse(Guid.CreateVersion7(), r.Name, r.Spent))]);


    [Fact]
    public void An_address_with_a_month_opens_on_it() // MonthScreen (#91): the rest of the address rules are in MonthScreenTests
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/?mes=2026-11");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".month")));
        return page;
    }

    private static void Arrow(IRenderedComponent<Routes> page, string label) => page.Find($"button[aria-label='{label}']").Click();
}
