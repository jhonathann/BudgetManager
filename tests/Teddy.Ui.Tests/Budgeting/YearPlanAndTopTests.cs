using Teddy.Contracts.Budgeting;
using Teddy.Domain.Categories;
using Teddy.Ui.Budgeting;

namespace Teddy.Ui.Tests.Budgeting;

/// <summary>
/// «Presupuesto frente a lo gastado» and «Los rubros que más se llevaron» (D34, #153), and the savings card's share of
/// its target. Today is 13 December 2026: January to November are closed. Amounts are made up (D12).
/// </summary>
public class YearPlanAndTopTests : UiTestContext
{
    private static readonly decimal[] Monthly = [.. Enumerable.Repeat(100_000m, 12)];

    private static CategoryYearResponse Category(string name, CategoryKind kind, decimal[] targets, decimal[] spent, string rubro = "Rubro", decimal opening = 0) =>
        new(Guid.CreateVersion7(), name, false, "#7FB2FF", kind, targets, spent,
            [new ConceptYearResponse(Guid.CreateVersion7(), "Concepto", false, spent, [new RubroYearResponse(Guid.CreateVersion7(), rubro, false, spent)])],
            YearData.Balances(opening, targets, spent));

    private static YearView Year(DateOnly? start, params CategoryYearResponse[] categories) =>
        YearView.Of(new YearSummaryResponse(2026, start, YearData.Months((1, 1_000_000m)), categories), new(2026, 12, 13));

    private static readonly YearView Planned = Year(new(2026, 1, 1),
        Category("Hogar", CategoryKind.Spending, Monthly, YearData.Months((1, 300_000m), (2, 1_000_000m)), "Arriendo"),
        Category("Salidas", CategoryKind.Spending, Monthly, YearData.Months((1, 200_000m)), "Restaurantes"),
        Category("Viajes", CategoryKind.Fund, new decimal[12], YearData.Months((3, 30_000m)), "Bus", opening: 50_000m), // carried from last year
        Category("Ahorro", CategoryKind.Savings, YearData.Months((1, 100_000m)), YearData.Months((1, 120_000m)), "Cuenta"),
        Category("Fondo", CategoryKind.Savings, new decimal[12], YearData.Months((2, 10_000m)), "Extra"));

    [Fact]
    public void Each_category_says_how_it_went_against_its_plan_over_the_closed_months()
    {
        var plans = Render<YearPlans>(p => p.Add(c => c.Figures, Planned));

        Assert.Equal("De enero a noviembre · la marca es lo disponible, con lo que traía (en el ahorro, la meta)", Spaces(plans.Find(".summary-chart-note").TextContent));
        var rows = plans.FindAll(".summary-plan");
        Assert.Equal(
            [("Hogar", "Excedido", "danger"), ("Salidas", "Dentro", "success"), ("Viajes", "Dentro", "success"), ("Ahorro", "120 % de la meta", "success"), ("Fondo", "Sin meta", "muted")],
            rows.Select(r => (Clean(r.QuerySelector(".summary-plan-name")!.TextContent), Spaces(r.QuerySelector(".budget-status")!.TextContent), r.QuerySelector(".budget-status")!.ClassName!.Split(' ')[^1])));
        Assert.Equal("$ 1.300.000 de $ 1.100.000 disponibles · 11 de 11 meses por encima", Spaces(rows[0].QuerySelector(".summary-plan-note")!.TextContent)); // short from January, carried on
        Assert.Equal("$ 200.000 de $ 1.100.000 disponibles · 1 de 11 meses por encima", Spaces(rows[1].QuerySelector(".summary-plan-note")!.TextContent)); // January only
        Assert.Equal("$ 30.000 de $ 50.000 disponibles · 0 de 11 meses por encima", Spaces(rows[2].QuerySelector(".summary-plan-note")!.TextContent)); // no plan: what it carried in
        Assert.Equal("$ 120.000 de $ 100.000 · 1 de 1 mes con la meta cumplida", Spaces(rows[3].QuerySelector(".summary-plan-note")!.TextContent)); // only January had a target
        Assert.Equal("Ahorrado $ 10.000", Spaces(rows[4].QuerySelector(".summary-plan-note")!.TextContent));
        Assert.Equal("width: 95.2%; --swatch: light-dark(#1D5FD1, #7FB2FF)", rows[0].QuerySelector(".meter-fill")!.GetAttribute("style")); // 119 % of what it had (rounded as Inicio's), of the 125 % the bar holds
        Assert.Equal("width: 96%; --swatch: light-dark(#1D5FD1, #7FB2FF)", rows[3].QuerySelector(".meter-fill")!.GetAttribute("style")); // 120 % of 125 %
        Assert.Equal("width: 48%; --swatch: light-dark(#1D5FD1, #7FB2FF)", rows[2].QuerySelector(".meter-fill")!.GetAttribute("style")); // 60 % of what it had, of 125 %
        Assert.Null(rows[4].QuerySelector(".meter")); // no target, no bar
        Assert.Equal("left: 80%", rows[0].QuerySelector(".summary-plan-mark")!.GetAttribute("style")); // what it had, of the 125 % the bar holds
    }

    [Fact]
    public void A_bar_goes_at_most_a_quarter_over_the_plan()
    {
        var year = Year(new(2026, 1, 1), Category("Hogar", CategoryKind.Spending, YearData.Months((1, 100_000m)), YearData.Months((1, 500_000m))));

        var plans = Render<YearPlans>(p => p.Add(c => c.Figures, year));

        Assert.StartsWith("width: 100%", plans.Find(".meter-fill").GetAttribute("style"));
    }

    [Fact]
    public void With_one_closed_month_the_months_read_in_the_singular()
    {
        var year = YearView.Of(new YearSummaryResponse(2026, new(2026, 11, 1), new decimal[12],
            [Category("Hogar", CategoryKind.Spending, Monthly, YearData.Months((11, 50_000m))) with { Remaining = YearData.Months((11, 50_000m), (12, 150_000m)) }]), new(2026, 12, 13)); // from November, when the budget starts

        var plans = Render<YearPlans>(p => p.Add(c => c.Figures, year));

        Assert.Equal("Noviembre · la marca es lo disponible, con lo que traía (en el ahorro, la meta)", Spaces(plans.Find(".summary-chart-note").TextContent));
        Assert.Equal("$ 50.000 de $ 100.000 disponibles · 0 de 1 mes por encima", Spaces(plans.Find(".summary-plan-note").TextContent));
    }

    [Fact]
    public void Without_closed_months_or_plans_there_is_nothing_to_compare()
    {
        var noneClosed = YearView.Of(new YearSummaryResponse(2026, new(2026, 12, 1), new decimal[12],
            [Category("Hogar", CategoryKind.Spending, Monthly, YearData.Months((12, 50_000m)))]), new(2026, 12, 13));
        var nothing = Year(new(2026, 1, 1));

        Assert.Empty(Render<YearPlans>(p => p.Add(c => c.Figures, noneClosed)).Markup.Trim());
        Assert.Empty(Render<YearPlans>(p => p.Add(c => c.Figures, nothing)).Markup.Trim());
    }

    [Fact]
    public void The_top_rubros_say_their_concept_amount_and_share_with_a_bar_against_the_first()
    {
        var top = Render<YearTopRubros>(p => p.Add(c => c.Figures, Planned));

        var items = top.FindAll(".summary-top-item");
        Assert.Equal(["Arriendo Concepto", "Restaurantes Concepto", "Bus Concepto"], items.Select(i => Clean(i.QuerySelector(".summary-top-name")!.TextContent)));
        Assert.Equal("$ 1.300.000 · 85 %", Spaces(items[0].QuerySelector(".summary-top-amount")!.TextContent)); // the table's share of spending
        Assert.Equal("width: 100%; --swatch: light-dark(#1D5FD1, #7FB2FF)", items[0].QuerySelector(".meter-fill")!.GetAttribute("style"));
        Assert.Equal("width: 15.38%; --swatch: light-dark(#1D5FD1, #7FB2FF)", items[1].QuerySelector(".meter-fill")!.GetAttribute("style")); // 200.000 of 1.300.000
    }

    [Fact]
    public void Without_spending_there_are_no_top_rubros()
    {
        var year = Year(new(2026, 1, 1), Category("Ahorro", CategoryKind.Savings, Monthly, YearData.Months((1, 120_000m))));

        Assert.Empty(Render<YearTopRubros>(p => p.Add(c => c.Figures, year)).Markup.Trim());
    }

    [Fact]
    public void The_savings_card_says_its_share_of_the_target_too()
    {
        var tab = Render<YearTab>(p => p.Add(c => c.Figures, Planned));

        Assert.Equal("13 % de lo que entró · 120 % de su meta hasta noviembre", Spaces(tab.Find(".summary-saved-note").TextContent)); // 130.000 saved, of 1.000.000 in; Ahorro's 120.000 of its 100.000 (Fondo has no target)
    }

    [Fact]
    public void Archived_categories_rubros_and_concepts_say_so()
    {
        var old = Category("Viejo", CategoryKind.Spending, Monthly, YearData.Months((1, 50_000m))) with { Archived = true };
        old = old with { Concepts = [old.Concepts[0] with { Archived = true, Rubros = [old.Concepts[0].Rubros[0] with { Archived = true }] }] };
        var year = Year(new(2026, 1, 1), old);

        Assert.Single(Render<YearPlans>(p => p.Add(c => c.Figures, year)).FindAll(".summary-plan-name .archived-chip"));
        Assert.Equal(2, Render<YearTopRubros>(p => p.Add(c => c.Figures, year)).FindAll(".summary-top-name .archived-chip").Count);
    }

    [Fact]
    public void Without_plans_or_top_rubros_the_pair_is_left_out()
    {
        var saving = Year(new(2026, 1, 1), Category("Ahorro", CategoryKind.Savings, new decimal[12], new decimal[12]) with { Spent = YearData.Months((12, 5_000m)) });

        Assert.Empty(Render<YearTab>(p => p.Add(c => c.Figures, saving)).FindAll(".summary-pair"));
    }

    [Fact]
    public void A_phone_shows_five_top_rubros_until_it_asks_for_them_all()
    {
        var year = Year(new(2026, 1, 1), [.. Enumerable.Range(1, 7).Select(i => Category($"C{i}", CategoryKind.Spending, new decimal[12], YearData.Months((1, i * 10_000m)), $"R{i}"))]);

        var top = Render<YearTopRubros>(p => p.Add(c => c.Figures, year));

        Assert.Equal(["R2", "R1"], top.FindAll(".summary-top-more .summary-top-name").Select(n => Clean(n.TextContent).Split(' ')[0])); // the 6th and 7th, the smallest
        var all = top.Find("button.summary-top-all");
        Assert.Equal(("Ver los 7", "false", "top-list"), (all.TextContent.Trim(), all.GetAttribute("aria-expanded"), all.GetAttribute("aria-controls")));
        Assert.DoesNotContain("all", top.Find("#top-list").ClassList);

        all.Click();

        Assert.Equal(("Ver menos", "true"), (top.Find("button.summary-top-all").TextContent.Trim(), top.Find("button.summary-top-all").GetAttribute("aria-expanded")));
        Assert.Contains("all", top.Find("#top-list").ClassList);
    }

    [Fact]
    public void Five_top_rubros_or_fewer_need_no_button()
    {
        var five = Year(new(2026, 1, 1), [.. Enumerable.Range(1, 5).Select(i => Category($"C{i}", CategoryKind.Spending, new decimal[12], YearData.Months((1, i * 10_000m)), $"R{i}"))]);

        var top = Render<YearTopRubros>(p => p.Add(c => c.Figures, five));

        Assert.Equal(5, top.FindAll(".summary-top-item").Count);
        Assert.Empty(top.FindAll("button, .summary-top-more"));
        Assert.Empty(Render<YearTopRubros>(p => p.Add(c => c.Figures, Planned)).FindAll("button"));
    }

    [Fact]
    public void One_that_went_over_with_nothing_to_spend_has_a_full_bar_and_one_with_nothing_at_all_no_bar()
    {
        var year = Year(new(2026, 1, 1),
            Category("Viajes", CategoryKind.Fund, new decimal[12], YearData.Months((3, 30_000m)), "Bus"), // nothing carried in, nor planned
            Category("Devueltos", CategoryKind.Spending, new decimal[12], YearData.Months((2, -5_000m)), "Reembolso")); // only money back

        var rows = Render<YearPlans>(p => p.Add(c => c.Figures, year)).FindAll(".summary-plan");

        Assert.Equal(("Excedido", "Gastado $ 30.000 · 9 de 11 meses por encima"), (Spaces(rows[0].QuerySelector(".budget-status")!.TextContent), Spaces(rows[0].QuerySelector(".summary-plan-note")!.TextContent)));
        Assert.StartsWith("width: 100%", rows[0].QuerySelector(".meter-fill")!.GetAttribute("style"));
        Assert.Equal(("Sin presupuesto", "Gastado -$ 5.000"), (Spaces(rows[1].QuerySelector(".budget-status")!.TextContent), Spaces(rows[1].QuerySelector(".summary-plan-note")!.TextContent)));
        Assert.Null(rows[1].QuerySelector(".meter"));
    }

    [Fact]
    public void Without_a_saved_budget_a_category_has_nothing_available()
    {
        var year = Year(null, Category("Hogar", CategoryKind.Spending, new decimal[12], YearData.Months((1, 50_000m))) with { Remaining = new decimal[12] }); // the API's, with no budget

        var row = Render<YearPlans>(p => p.Add(c => c.Figures, year)).Find(".summary-plan");

        Assert.Equal(("Sin presupuesto", "Gastado $ 50.000"), (Spaces(row.QuerySelector(".budget-status")!.TextContent), Spaces(row.QuerySelector(".summary-plan-note")!.TextContent)));
        Assert.Null(row.QuerySelector(".meter"));
    }

    [Fact]
    public void One_whose_targets_covered_what_it_came_in_short_has_an_empty_bar()
    {
        var year = Year(new(2026, 1, 1), Category("Hogar", CategoryKind.Spending, YearData.Months((1, 600_000m)), new decimal[12], opening: -600_000m));

        var row = Render<YearPlans>(p => p.Add(c => c.Figures, year)).Find(".summary-plan");

        Assert.Equal(("Dentro", "$ 0 de $ 0 disponibles · 0 de 11 meses por encima"), (Spaces(row.QuerySelector(".budget-status")!.TextContent), Spaces(row.QuerySelector(".summary-plan-note")!.TextContent)));
        Assert.StartsWith("width: 0%", row.QuerySelector(".meter-fill")!.GetAttribute("style"));
    }

    [Fact]
    public void One_within_that_only_got_money_back_has_an_empty_bar_and_what_it_had_shows_below_0_too()
    {
        var year = Year(new(2026, 1, 1),
            Category("Salidas", CategoryKind.Spending, Monthly, YearData.Months((1, -5_000m))), // a refund, nothing spent
            Category("Hogar", CategoryKind.Spending, YearData.Months((1, 300_000m)), YearData.Months((1, -1_000_000m)), opening: -1_000_000m)); // came in short; a big refund

        var rows = Render<YearPlans>(p => p.Add(c => c.Figures, year)).FindAll(".summary-plan");

        Assert.Equal(
            [("-$ 5.000 de $ 1.100.000 disponibles · 0 de 11 meses por encima", "width: 0%"), ("-$ 1.000.000 de -$ 700.000 disponibles · 0 de 11 meses por encima", "width: 0%")],
            rows.Select(r => (Spaces(r.QuerySelector(".summary-plan-note")!.TextContent), r.QuerySelector(".meter-fill")!.GetAttribute("style")!.Split(';')[0])));
    }
}
