using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Budgeting;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>«Resumen»'s «Año» tab on its own (D34, #153): what it shows, in which order. Amounts are made up (D12).</summary>
public class YearTabTests : UiTestContext
{
    [Fact]
    public void The_tab_shows_the_cards_the_charts_budget_vs_actual_and_the_top_rubros_then_the_table()
    {
        var year = YearView.Of(new YearSummaryResponse(2026, new(2026, 1, 1), YearData.Months((1, 1_000_000m)),
            [new CategoryYearResponse(Guid.CreateVersion7(), "Hogar", false, "#7FB2FF", CategoryKind.Spending, YearData.Months((1, 400_000m)), YearData.Months((1, 300_000m)),
                [new ConceptYearResponse(Guid.CreateVersion7(), "Vivienda", false, YearData.Months((1, 300_000m)),
                    [new RubroYearResponse(Guid.CreateVersion7(), "Arriendo", false, YearData.Months((1, 300_000m)))])])]), new(2026, 12, 13));

        var tab = Render<YearTab>(p => p.Add(c => c.Figures, year));

        Assert.NotNull(tab.Find(".summary-cards"));
        Assert.Equal(
            ["Gasto por mes", "Ingresos, gasto y ahorro", "Presupuesto frente a lo gastado", "Los rubros que más se llevaron", "Por categoría"],
            tab.FindAll("h2").Select(h => h.TextContent));
    }

    [Fact]
    public void A_year_with_nothing_shows_neither_cards_nor_charts()
    {
        var tab = Render<YearTab>(p => p.Add(c => c.Figures, YearView.Of(new YearSummaryResponse(2026, null, new decimal[12], []), new(2026, 12, 13))));

        Assert.Equal("Nada planeado ni gastado en 2026.", tab.Find(".empty").TextContent);
        Assert.Empty(tab.FindAll("h2, .summary-cards"));
    }
}
