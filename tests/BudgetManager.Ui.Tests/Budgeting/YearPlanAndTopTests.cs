using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Budgeting;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>
/// «Presupuesto frente a lo gastado» and «Los rubros que más se llevaron» (D34, #153), and the savings card's share of
/// its target. Today is 13 December 2026: January to November are closed. Amounts are made up (D12).
/// </summary>
public class YearPlanAndTopTests : UiTestContext
{
    private static readonly decimal[] Monthly = [.. Enumerable.Repeat(100_000m, 12)];

    private static CategoryYearResponse Category(string name, CategoryKind kind, decimal[] targets, decimal[] spent, string rubro = "Rubro") =>
        new(Guid.CreateVersion7(), name, false, "#7FB2FF", kind, targets, spent,
            [new ConceptYearResponse(Guid.CreateVersion7(), "Concepto", false, spent, [new RubroYearResponse(Guid.CreateVersion7(), rubro, false, spent)])]);

    private static YearView Year(DateOnly? start, params CategoryYearResponse[] categories) =>
        YearView.Of(new YearSummaryResponse(2026, start, YearData.Months((1, 1_000_000m)), categories), new(2026, 12, 13));

    private static readonly YearView Planned = Year(new(2026, 1, 1),
        Category("Hogar", CategoryKind.Spending, Monthly, YearData.Months((1, 300_000m), (2, 1_000_000m)), "Arriendo"),
        Category("Salidas", CategoryKind.Spending, Monthly, YearData.Months((1, 200_000m)), "Restaurantes"),
        Category("Viajes", CategoryKind.Fund, new decimal[12], YearData.Months((3, 30_000m)), "Bus"),
        Category("Ahorro", CategoryKind.Savings, YearData.Months((1, 100_000m)), YearData.Months((1, 120_000m)), "Cuenta"),
        Category("Fondo", CategoryKind.Savings, new decimal[12], YearData.Months((2, 10_000m)), "Extra"));

    [Fact]
    public void Each_category_says_how_it_went_against_its_plan_over_the_closed_months()
    {
        var plans = Render<YearPlans>(p => p.Add(c => c.Figures, Planned));

        Assert.Equal("De enero a noviembre · la marca es lo planeado", Spaces(plans.Find(".summary-chart-note").TextContent));
        var rows = plans.FindAll(".summary-plan");
        Assert.Equal(
            [("Hogar", "Excedido", "danger"), ("Salidas", "Dentro", "success"), ("Viajes", "Sin presupuesto", "muted"), ("Ahorro", "120 % de la meta", "success"), ("Fondo", "Sin meta", "muted")],
            rows.Select(r => (r.QuerySelector(".summary-plan-name")!.TextContent, Spaces(r.QuerySelector(".summary-plan-status")!.TextContent), r.QuerySelector(".summary-plan-status")!.ClassName!.Split(' ')[^1])));
        Assert.Equal("$ 1.300.000 de $ 1.100.000 · 2 de 11 meses por encima", Spaces(rows[0].QuerySelector(".summary-plan-note")!.TextContent)); // January and February
        Assert.Equal("$ 120.000 de $ 100.000 · 1 de 11 meses con la meta cumplida", Spaces(rows[3].QuerySelector(".summary-plan-note")!.TextContent));
        Assert.Equal(("Gastado $ 30.000", "Ahorrado $ 10.000"), (Spaces(rows[2].QuerySelector(".summary-plan-note")!.TextContent), Spaces(rows[4].QuerySelector(".summary-plan-note")!.TextContent)));
        Assert.Equal("width: 94.55%; --swatch: #7FB2FF", rows[0].QuerySelector(".meter-fill")!.GetAttribute("style")); // 118 % of the plan, of the 125 % the bar holds
        Assert.Equal("width: 96%; --swatch: #7FB2FF", rows[3].QuerySelector(".meter-fill")!.GetAttribute("style")); // 120 % of 125 %
        Assert.Null(rows[2].QuerySelector(".meter")); // no plan, no bar
        Assert.NotNull(rows[0].QuerySelector(".summary-plan-mark"));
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
            [Category("Hogar", CategoryKind.Spending, Monthly, YearData.Months((11, 50_000m)))]), new(2026, 12, 13));

        var plans = Render<YearPlans>(p => p.Add(c => c.Figures, year));

        Assert.Equal("Noviembre · la marca es lo planeado", Spaces(plans.Find(".summary-chart-note").TextContent));
        Assert.Equal("$ 50.000 de $ 100.000 · 0 de 1 mes por encima", Spaces(plans.Find(".summary-plan-note").TextContent));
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
        Assert.Equal("width: 100%; --swatch: #7FB2FF", items[0].QuerySelector(".meter-fill")!.GetAttribute("style"));
        Assert.Equal("width: 15.38%; --swatch: #7FB2FF", items[1].QuerySelector(".meter-fill")!.GetAttribute("style")); // 200.000 of 1.300.000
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

        Assert.Equal("13 % de lo que entró · 130 % de su meta", Spaces(tab.Find(".summary-saved-note").TextContent)); // 130.000 saved, of 1.000.000 in and of the 100.000 planned
    }
}
