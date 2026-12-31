using Teddy.Contracts.Budgeting;
using Teddy.Domain.Categories;
using Teddy.Ui.Budgeting;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Budgeting;

/// <summary>
/// «Resumen»'s charts (D34, #153), drawn in the app's own markup: «Gasto por mes» (a segment per category that spent,
/// opening its month's movements) and «Ingresos, gasto y ahorro». Today is 13 December 2026. Amounts are made up (D12).
/// </summary>
public class YearChartsTests : UiTestContext
{
    private static readonly Guid HomeId = Guid.CreateVersion7();

    private static CategoryYearResponse Category(Guid id, string name, CategoryKind kind, string color, decimal[] spent) =>
        new(id, name, false, color, kind, new decimal[12], spent, [], new decimal[12]);

    private static YearView Year(decimal[] income, params CategoryYearResponse[] categories) =>
        YearView.Of(new YearSummaryResponse(2026, new(2026, 1, 1), income, categories), new(2026, 12, 13));

    private static readonly YearView Spending = Year(YearData.Months((1, 2_000_000m)),
        Category(HomeId, "Hogar", CategoryKind.Spending, "#7FB2FF", YearData.Months((1, 600_000m), (2, 300_000m), (12, 900_000m))),
        Category(Guid.CreateVersion7(), "Viajes", CategoryKind.Fund, "#123456", YearData.Months((1, 200_000m))), // a colour outside the palette
        Category(Guid.CreateVersion7(), "Ahorro", CategoryKind.Savings, "#5BD46A", YearData.Months((1, 400_000m))));

    [Fact]
    public void Each_month_stacks_its_categories_that_spent_each_opening_its_movements()
    {
        var chart = Render<YearSpendingChart>(p => p.Add(c => c.Figures, Spending));

        Assert.Equal("Gasto por mes", chart.Find("h2").TextContent);
        var january = chart.FindAll(".summary-chart-column")[0];
        Assert.Equal("height: 88.89%", january.QuerySelector(".summary-chart-bar")!.GetAttribute("style")); // 800.000 of December's 900.000
        Assert.Equal("800 mil", Spaces(january.QuerySelector(".summary-chart-total")!.TextContent));
        Assert.Equal("$ 800.000", Spaces(january.QuerySelector(".summary-chart-total")!.GetAttribute("title")!)); // the full amount
        var segments = january.QuerySelectorAll(".summary-chart-segment");
        Assert.Equal($"movements?mes=2026-01&categoria={HomeId}", segments[0].GetAttribute("href"));
        Assert.Equal("Hogar, enero de 2026: $ 600.000 · 75 % del mes", Spaces(segments[0].GetAttribute("title")!));
        Assert.Equal(($"{Swatches.Style("#7FB2FF")}; flex-grow: 75", "flex-grow: 25"), (segments[0].GetAttribute("style"), segments[1].GetAttribute("style"))); // CompositionBar's weights
        Assert.Equal("-1", segments[0].GetAttribute("tabindex")); // the table below has the same links for the keyboard
        Assert.Equal(["Hogar", "Viajes"], chart.FindAll(".summary-legend-item").Select(l => l.TextContent.Trim())); // no savings
        Assert.Empty(chart.FindAll(".summary-chart-column")[2].QuerySelectorAll(".summary-chart-segment"));
        Assert.Equal("", chart.FindAll(".summary-chart-column")[2].QuerySelector(".summary-chart-total")!.TextContent);
        Assert.False(chart.FindAll(".summary-chart-column")[2].QuerySelector(".summary-chart-total")!.HasAttribute("title"));
    }

    [Fact]
    public void The_month_in_progress_is_fainter_and_the_average_a_line_with_its_value_said()
    {
        var chart = Render<YearSpendingChart>(p => p.Add(c => c.Figures, Spending));

        Assert.Contains("in-progress", chart.FindAll(".summary-chart-column")[11].ClassList);
        Assert.DoesNotContain("in-progress", chart.FindAll(".summary-chart-column")[10].ClassList);
        Assert.Equal("bottom: 11.11%", chart.Find(".summary-chart-average").GetAttribute("style")); // 1.100.000 / 11 of 900.000
        Assert.Equal("Sin el ahorro · la línea es el promedio de los meses cerrados, 100 mil · clic en una parte: sus movimientos", Spaces(chart.Find(".summary-chart-note").TextContent.Replace(chart.Find(".summary-chart-note .narrow-only").TextContent, ""))); // what a computer reads
        Assert.Equal("true", chart.Find(".summary-chart").GetAttribute("aria-hidden"));
        Assert.StartsWith("Gasto de 2026 por mes: enero $ 800.000, febrero $ 300.000,", Spaces(chart.Find("p.visually-hidden").TextContent));
        Assert.EndsWith("El mes más alto de los cerrados, enero.", chart.Find("p.visually-hidden").TextContent);
    }

    [Fact]
    public void Without_closed_months_there_is_no_line_nor_highest_month_to_say()
    {
        var year = YearView.Of(new YearSummaryResponse(2026, new(2026, 12, 1), new decimal[12],
            [Category(HomeId, "Hogar", CategoryKind.Spending, "#7FB2FF", YearData.Months((12, 50_000m)))]), new(2026, 12, 13));

        var chart = Render<YearSpendingChart>(p => p.Add(c => c.Figures, year));

        Assert.Empty(chart.FindAll(".summary-chart-average"));
        Assert.Equal(
            ("clic en una parte: sus movimientos", "los movimientos de cada mes, en «Por categoría»"), // a computer's, a phone's (CSS shows one)
            (chart.Find(".summary-chart-note .wide-only").TextContent, chart.Find(".summary-chart-note .narrow-only").TextContent));
        Assert.StartsWith("Sin el ahorro · ", Spaces(chart.Find(".summary-chart-note").TextContent));
        Assert.EndsWith("diciembre $ 50.000.", Spaces(chart.Find("p.visually-hidden").TextContent));
    }

    [Fact]
    public void A_month_that_got_more_back_than_it_spent_still_shows_what_was_spent()
    {
        var year = Year(new decimal[12],
            Category(HomeId, "Hogar", CategoryKind.Spending, "#7FB2FF", YearData.Months((1, 100_000m))),
            Category(Guid.CreateVersion7(), "Viajes", CategoryKind.Fund, "#F5C451", YearData.Months((1, -200_000m)))); // got more back

        var chart = Render<YearSpendingChart>(p => p.Add(c => c.Figures, year));

        Assert.Equal("Hogar, enero de 2026: $ 100.000 · 100 % del mes", Spaces(chart.Find(".summary-chart-segment").GetAttribute("title")!)); // all of its bar
        Assert.Equal("-100 mil", Spaces(chart.Find(".summary-chart-total").TextContent)); // the month's net
    }

    [Fact]
    public void A_bar_whose_month_nets_nothing_still_says_its_total()
    {
        var year = Year(new decimal[12],
            Category(HomeId, "Hogar", CategoryKind.Spending, "#7FB2FF", YearData.Months((1, 100_000m))),
            Category(Guid.CreateVersion7(), "Viajes", CategoryKind.Fund, "#F5C451", YearData.Months((1, -100_000m))));

        var chart = Render<YearSpendingChart>(p => p.Add(c => c.Figures, year));

        Assert.Equal("0", chart.Find(".summary-chart-total").TextContent); // a bar is drawn: it gets its label
    }

    [Fact]
    public void Without_spending_there_is_no_spending_chart()
    {
        var chart = Render<YearSpendingChart>(p => p.Add(c => c.Figures, Year(new decimal[12])));

        Assert.Empty(chart.Markup.Trim());
    }

    [Fact]
    public void Each_month_flows_as_income_spending_and_saving_with_the_share_saved()
    {
        var chart = Render<YearFlowChart>(p => p.Add(c => c.Figures, Spending));

        Assert.Equal("Ingresos, gasto y ahorro", chart.Find("h2").TextContent);
        Assert.Equal("Ahorraste 20 % de lo que entró en el año", Spaces(chart.Find(".summary-flow-saved").TextContent));
        var january = chart.FindAll(".summary-flow-month")[0].QuerySelectorAll(".summary-flow-bar");
        Assert.Equal(["height: 100%", "height: 40%", "height: 20%"], january.Select(b => b.GetAttribute("style")));
        Assert.Equal("Ingresos, enero de 2026: $ 2.000.000", Spaces(january[0].GetAttribute("title")!));
        Assert.Equal("Ahorro, enero de 2026: $ 400.000", Spaces(january[2].GetAttribute("title")!));
        var rates = chart.FindAll(".summary-flow-rates span").Select(r => Spaces(r.TextContent)).ToList();
        Assert.Equal(("20 %", "—"), (rates[0], rates[1])); // nothing came in in February
        Assert.Contains("in-progress", chart.FindAll(".summary-flow-month")[11].ClassList);
        var spoken = Spaces(chart.Find("p.visually-hidden").TextContent);
        Assert.StartsWith("En 2026 entraron $ 2.000.000, se gastaron $ 2.000.000 y se ahorraron $ 400.000 (20 % de lo que entró). Por mes: enero, entraron $ 2.000.000, se gastaron $ 800.000 y se ahorraron $ 400.000 (20 %); febrero, entraron $ 0, se gastaron $ 300.000 y se ahorraron $ 0;", spoken);
        Assert.EndsWith("diciembre, entraron $ 0, se gastaron $ 900.000 y se ahorraron $ 0.", spoken); // what the table lacks: each month's income and saving
    }

    [Fact]
    public void Without_income_there_is_no_share_saved_and_without_anything_no_chart()
    {
        var noIncome = Render<YearFlowChart>(p => p.Add(c => c.Figures, Year(new decimal[12],
            Category(HomeId, "Hogar", CategoryKind.Spending, "#7FB2FF", YearData.Months((1, 600_000m))))));
        var nothing = Render<YearFlowChart>(p => p.Add(c => c.Figures, Year(new decimal[12])));

        Assert.Empty(noIncome.FindAll(".summary-flow-saved"));
        Assert.Contains("se ahorraron $ 0. Por mes:", Spaces(noIncome.Find("p.visually-hidden").TextContent));
        Assert.Empty(nothing.Markup.Trim());
    }

    [Fact]
    public void A_month_with_a_bar_shows_the_flow_chart_though_the_year_nets_nothing()
    {
        var year = Year(new decimal[12], Category(HomeId, "Hogar", CategoryKind.Spending, "#7FB2FF", YearData.Months((1, 50_000m), (3, -60_000m))));

        var chart = Render<YearFlowChart>(p => p.Add(c => c.Figures, year));

        Assert.Equal("height: 100%", chart.FindAll(".summary-flow-month")[0].QuerySelectorAll(".summary-flow-bar")[1].GetAttribute("style"));
    }

    [Theory]
    [InlineData(1)] // income only
    [InlineData(2)] // savings only
    public void Any_of_the_three_shows_the_flow_chart(int which)
    {
        var year = which == 1
            ? Year(YearData.Months((1, 1_000m)))
            : Year(new decimal[12], Category(HomeId, "Ahorro", CategoryKind.Savings, "#5BD46A", YearData.Months((1, 1_000m))));

        var chart = Render<YearFlowChart>(p => p.Add(c => c.Figures, year));

        Assert.Single(chart.FindAll("h2"));
    }
}
