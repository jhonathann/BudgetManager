using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Budgeting;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>
/// «Resumen»'s year in figures (D34, #153), on its own: each level's shares of spending add up to 100 %, what isn't spent
/// net has none, and the cards' figures. Today is 13 December 2026. Every category's spending is its concepts', and each
/// concept's its rubros' (as the API sends them). Amounts are made up (D12).
/// </summary>
public class YearViewTests
{
    private static readonly DateOnly Today = new(2026, 12, 13);

    private static RubroYearResponse Rubro(string name, params (int Month, decimal Amount)[] amounts) =>
        new(Guid.CreateVersion7(), name, false, YearData.Months(amounts));

    private static ConceptYearResponse Concept(string name, params RubroYearResponse[] rubros) =>
        new(Guid.CreateVersion7(), name, false, Sum(rubros.Select(r => r.Spent)), rubros);

    private static CategoryYearResponse Category(string name, CategoryKind kind, params ConceptYearResponse[] concepts) =>
        new(Guid.CreateVersion7(), name, false, "#7FB2FF", kind, new decimal[12], Sum(concepts.Select(c => c.Spent)), concepts, new decimal[12]);

    private static decimal[] Sum(IEnumerable<IReadOnlyList<decimal>> each) =>
        [.. Enumerable.Range(0, 12).Select(i => each.Sum(m => m[i]))];

    private static YearView View(DateOnly? budgetStartsOn, decimal[] income, params CategoryYearResponse[] categories) =>
        YearView.Of(new YearSummaryResponse(2026, budgetStartsOn, income, categories), Today);

    [Fact]
    public void Each_levels_shares_add_up_to_100_and_what_got_more_back_has_none()
    {
        var view = View(new(2026, 1, 1), new decimal[12],
            Category("Hogar", CategoryKind.Spending,
                Concept("Vivienda", Rubro("Arriendo", (1, 600_000m)), Rubro("Servicios", (1, 200_000m))),
                Concept("Reembolsos", Rubro("Devueltos", (2, -100_000m)))), // got more back than it spent
            Category("Viajes", CategoryKind.Fund, Concept("Transporte", Rubro("Bus", (3, 300_000m)))),
            Category("Ahorro", CategoryKind.Savings, Concept("Cuenta", Rubro("Mensual", (1, 500_000m)))));

        Assert.Equal(["70 %", "30 %", "—"], view.Categories.Select(c => c.Row.Share.Replace('\u00A0', ' '))); // 700.000 and 300.000 net
        var details = view.Categories.SelectMany(c => c.Details).ToList();
        Assert.Equal(
            [("Vivienda", "73 %"), ("Arriendo", "55 %"), ("Servicios", "18 %"), ("Reembolsos", "—"), ("Devueltos", "—"), ("Transporte", "27 %"), ("Bus", "27 %"), ("Cuenta", "—"), ("Mensual", "—")],
            details.Select(d => (d.Name, d.Share.Replace('\u00A0', ' '))));
        Assert.Equal(
            [YearRowLevel.Concept, YearRowLevel.Rubro, YearRowLevel.Rubro],
            view.Categories[0].Details.Take(3).Select(d => d.Level));
        Assert.True(view.HasShares);
    }

    [Fact]
    public void Without_spending_there_are_no_shares()
    {
        var view = View(new(2026, 1, 1), new decimal[12], Category("Ahorro", CategoryKind.Savings, Concept("Cuenta", Rubro("Mensual", (1, 500_000m)))));

        Assert.False(view.HasShares);
        Assert.Equal("—", view.Categories[0].Row.Share);
    }

    [Fact]
    public void The_cards_figures_spent_saved_and_how_far_the_highest_month_was_above_the_average()
    {
        var view = View(new(2026, 1, 1), YearData.Months((1, 2_000_000m), (2, 2_000_000m)),
            Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 100_000m), (2, 300_000m), (12, 900_000m)))),
            Category("Ahorro", CategoryKind.Savings, Concept("Cuenta", Rubro("Mensual", (1, 400_000m)))));

        Assert.Equal((1_300_000m, 400_000m, 4_000_000m), (view.Spent, view.Saved, view.Income));
        Assert.Equal(0.1m, view.SavedShare);
        Assert.Equal(400_000m / 11, view.Average); // January to November
        Assert.Equal(1, view.Highest); // February; December is in progress
        Assert.Equal((300_000m - (400_000m / 11)) / (400_000m / 11), view.AboveAverage);
        Assert.Equal(11, view.InProgress);
        Assert.Null(view.StartsLater);
    }

    [Fact]
    public void Without_income_nothing_was_saved_of_it_and_a_highest_month_at_the_average_isnt_above_it()
    {
        var view = View(new(2026, 11, 1), new decimal[12], Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (11, 100_000m)))));

        Assert.Null(view.SavedShare);
        Assert.Equal(10, view.Highest); // November, the only closed month: its own average
        Assert.Null(view.AboveAverage);
    }

    [Theory]
    [InlineData(12, true)]  // the budget starts in December: no month closed before it
    [InlineData(1, false)]  // it starts in January: the months closed since
    public void When_no_month_closed_before_the_budget_it_says_when_it_starts(int startMonth, bool startsLater)
    {
        var start = new DateOnly(2026, startMonth, 1);
        var view = YearView.Of(new YearSummaryResponse(2026, start, new decimal[12], []), new(2026, startMonth == 12 ? 12 : 1, 13));

        Assert.Equal(startsLater ? start : null, view.StartsLater);
    }

    [Fact]
    public void Each_months_bar_stacks_the_categories_that_spent_as_tall_as_its_share_of_the_busiest()
    {
        var view = View(new(2026, 1, 1), new decimal[12],
            Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 600_000m), (2, 300_000m)), Rubro("Devueltos", (2, -100_000m)))),
            Category("Viajes", CategoryKind.Fund, Concept("Transporte", Rubro("Bus", (1, 200_000m), (2, -50_000m)))),
            Category("Ahorro", CategoryKind.Savings, Concept("Cuenta", Rubro("Mensual", (1, 999_000m)))));

        Assert.Equal(800_000m, view.SpendingTop); // January's spending; savings isn't part of it
        var (january, february) = (view.Bars[0], view.Bars[1]);
        Assert.Equal((800_000m, 800_000m, 1m), (january.Total, january.Stacked, january.Height));
        Assert.Equal([("Hogar", "75 %"), ("Viajes", "25 %")], january.Segments.Select(g => (g.Category.Name, g.ShareOfBar.Replace('\u00A0', ' '))));
        Assert.Equal((150_000m, 200_000m, 0.25m), (february.Total, february.Stacked, february.Height)); // Viajes got money back: it nets the total, not the bar
        Assert.Equal([("Hogar", 200_000m, "100 %")], february.Segments.Select(g => (g.Category.Name, g.Amount, g.ShareOfBar.Replace('\u00A0', ' ')))); // all of its bar
        Assert.Equal(["Hogar", "Viajes"], view.SpendingCategories.Select(c => c.Name)); // the legend, in the table's order
        Assert.Equal(0, view.Bars[2].Height);
        Assert.Empty(view.Bars[2].Segments);
    }

    [Fact]
    public void The_average_line_sits_at_its_share_of_the_busiest_bar()
    {
        var view = View(new(2026, 1, 1), new decimal[12], Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 1_100_000m)))));

        Assert.Equal(0.0909m, decimal.Round(view.AverageHeight!.Value, 4)); // 100.000 a month (January to November) of 1.100.000
        Assert.Null(View(new(2026, 12, 1), new decimal[12], Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (12, 1m))))).AverageHeight); // no closed month
        Assert.Null(View(new(2026, 1, 1), new decimal[12]).AverageHeight); // no chart
        Assert.Null(View(new(2026, 1, 1), new decimal[12], Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 100_000m), (2, -300_000m))))).AverageHeight); // more came back than went
    }

    [Fact]
    public void Each_month_flows_as_income_spending_and_saving_against_the_years_largest()
    {
        var view = View(new(2026, 1, 1), YearData.Months((1, 2_000_000m), (2, 1_000_000m)),
            Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 500_000m), (3, 250_000m)))),
            Category("Ahorro", CategoryKind.Savings, Concept("Cuenta", Rubro("Mensual", (1, 400_000m), (3, -1m)))));

        var (january, march) = (view.Flows[0], view.Flows[2]);
        Assert.Equal((2_000_000m, 500_000m, 400_000m), (january.Income, january.Spent, january.Saved));
        Assert.Equal((1m, 0.25m, 0.2m, 0.2m), (january.IncomeHeight, january.SpentHeight, january.SavedHeight, january.SavedShare!.Value));
        Assert.Equal(0.5m, view.Flows[1].IncomeHeight);
        Assert.Equal((0m, 0.125m, 0m), (march.IncomeHeight, march.SpentHeight, march.SavedHeight)); // money taken out of savings: no bar
        Assert.Null(march.SavedShare); // nothing came in
        Assert.Equal(-1m, march.Saved);
        Assert.Equal(2_000_000m, view.FlowTop);
    }

    [Fact]
    public void A_year_with_nothing_has_flat_flows()
    {
        var view = View(new(2026, 1, 1), new decimal[12]);

        Assert.All(view.Flows, f => Assert.Equal((0m, 0m, 0m), (f.IncomeHeight, f.SpentHeight, f.SavedHeight)));
        Assert.Equal((0m, 0m), (view.SpendingTop, view.FlowTop));
        Assert.Empty(view.SpendingCategories);
    }

    [Fact]
    public void A_bars_shares_add_up_to_100_as_the_tables_do()
    {
        var even = View(new(2026, 1, 1), new decimal[12],
            Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 100_000m)))),
            Category("Viajes", CategoryKind.Spending, Concept("Bus", Rubro("Bus", (1, 100_000m)))),
            Category("Salidas", CategoryKind.Spending, Concept("Comidas", Rubro("Restaurantes", (1, 100_000m)))));
        var sliver = View(new(2026, 1, 1), new decimal[12],
            Category("Hogar", CategoryKind.Spending, Concept("Vivienda", Rubro("Arriendo", (1, 999_000m)))),
            Category("Viajes", CategoryKind.Spending, Concept("Bus", Rubro("Bus", (1, 4_000m)))));

        Assert.Equal(["34 %", "33 %", "33 %"], even.Bars[0].Segments.Select(g => g.ShareOfBar.Replace('\u00A0', ' ')));
        Assert.Equal(["> 99 %", "< 1 %"], sliver.Bars[0].Segments.Select(g => g.ShareOfBar.Replace('\u00A0', ' ')));
    }

    private static CategoryYearResponse Planned(string name, CategoryKind kind, decimal[] targets, params ConceptYearResponse[] concepts) =>
        Category(name, kind, concepts) with { Targets = targets };

    // A «Del mes» or fund category's plan, with what it had left at each month's end, carried on from what it brought (the API's).
    private static CategoryYearResponse Carried(string name, decimal[] targets, decimal opening, params ConceptYearResponse[] concepts)
    {
        var category = Category(name, CategoryKind.Spending, concepts) with { Targets = targets };
        return category with { Remaining = YearData.Balances(opening, targets, category.Spent) };
    }

    [Fact]
    public void Budget_vs_actual_measures_each_category_against_what_it_had_and_judges_by_what_was_left()
    {
        decimal[] monthly = [.. Enumerable.Repeat(100_000m, 12)];
        var view = View(new(2026, 1, 1), new decimal[12],
            Carried("Hogar", monthly, -800_000m, Concept("Vivienda", Rubro("Arriendo", (1, 150_000m), (2, 100_000m), (3, 100_000.4m), (12, 999_000m)))), // came in short
            Carried("Viajes", new decimal[12], 0m, Concept("Bus", Rubro("Bus", (4, 30_000m)))) with { Kind = CategoryKind.Fund }, // spent what it didn't have, without a plan
            Carried("Salidas", monthly, 0m, Concept("Comidas", Rubro("Restaurantes", (1, 100_100m)), Rubro("Bus", (12, 999_000m)))), // short in January only (December is in progress)
            Planned("Ahorro", CategoryKind.Savings, YearData.Months((1, 100_000m), (2, 100_000m)), Concept("Cuenta", Rubro("Mensual", (1, 100_000m), (2, 50_000m), (12, 70_000m)))), // January met at the target exactly
            Planned("Diciembre", CategoryKind.Spending, new decimal[12], Concept("Regalos", Rubro("Regalos", (12, 80_000m))))); // only the month in progress

        Assert.Equal(
            [
                ("Hogar", 300_000m, 350_000.4m, YearPlanStatus.Over, 11, 11, (decimal?)1.17m), // what it had: 1.100.000 of targets less the 800.000 it owed
                ("Viajes", 0m, 30_000m, YearPlanStatus.Over, 8, 11, null), // nothing to spend: short from April
                ("Salidas", 1_100_000m, 100_100m, YearPlanStatus.Within, 1, 11, 0.09m),
                ("Ahorro", 200_000m, 150_000m, YearPlanStatus.Target, 1, 2, 0.75m), // its target; two months had one
            ],
            view.Plans.Select(p => (p.Category.Name, p.Of, p.Spent, p.Status, p.Months, p.OutOf, p.Used)));
        Assert.Equal(0.75m, view.SavingsTargetShare); // 150.000 of 200.000, January to November (not December's 70.000)
    }

    [Fact]
    public void A_category_is_over_when_its_last_closed_month_ended_short_by_half_a_peso_and_its_bar_says_so_too()
    {
        static YearPlan Plan(decimal spent) => View(new(2026, 1, 1), new decimal[12],
            Carried("Hogar", YearData.Months((1, 100m)), 0m, Concept("V", Rubro("A", (1, spent))))).Plans[0];

        Assert.Equal((YearPlanStatus.Over, 11, (decimal?)1.01m), (Plan(100.5m).Status, Plan(100.5m).Months, Plan(100.5m).Used)); // past the mark
        Assert.Equal((YearPlanStatus.Within, 0, (decimal?)1m), (Plan(100.49m).Status, Plan(100.49m).Months, Plan(100.49m).Used)); // at it
        var carried = View(new(2026, 1, 1), new decimal[12], Carried("Hogar", new decimal[12], 50m, Concept("V", Rubro("A", (1, 50m))))).Plans[0];
        Assert.Equal((YearPlanStatus.Within, 50m, 0, (decimal?)1m), (carried.Status, carried.Of, carried.Months, carried.Used)); // no plan, but it had what it spent, carried from before
        var none = View(new(2026, 1, 1), new decimal[12], Carried("Hogar", new decimal[12], 0m, Concept("V", Rubro("A", (1, -50m))))).Plans[0];
        Assert.Equal((YearPlanStatus.NoBudget, 0m, (decimal?)null), (none.Status, none.Of, none.Used)); // money back, nothing to spend
    }

    [Fact]
    public void Without_a_saved_budget_nothing_was_available()
    {
        var plan = View(null, new decimal[12], Planned("Hogar", CategoryKind.Spending, new decimal[12], Concept("V", Rubro("A", (1, 50_000m))))).Plans[0]; // the API sends no balance then

        Assert.Equal((YearPlanStatus.NoBudget, 0m, (decimal?)null), (plan.Status, plan.Of, plan.Used));
    }

    [Fact]
    public void Spending_more_than_the_plan_with_what_was_carried_is_within()
    {
        var fund = View(new(2026, 1, 1), new decimal[12],
            Carried("Viajes", YearData.Months((1, 100m)), 50m, Concept("V", Rubro("Bus", (1, 150m)))) with { Kind = CategoryKind.Fund }).Plans[0]; // 50 brought from last year

        Assert.Equal((YearPlanStatus.Within, 150m, 0, (decimal?)1m), (fund.Status, fund.Of, fund.Months, fund.Used)); // its 100 plus the 50 it brought: all of it, not 150 % of the plan
    }

    [Fact]
    public void A_category_that_ended_short_shows_without_a_plan_or_spending()
    {
        var view = View(new(2026, 1, 1), new decimal[12],
            Carried("Viajes", new decimal[12], -200_000m, Concept("V", Rubro("Bus", (12, 10_000m)))), // short since last year; only December spent
            Carried("Quieto", new decimal[12], 0m, Concept("Q", Rubro("Nada", (12, 10_000m))))); // nothing to say

        var plan = Assert.Single(view.Plans);
        Assert.Equal(("Viajes", YearPlanStatus.Over, 0m, 11), (plan.Category.Name, plan.Status, plan.Spent, plan.Months));
    }

    [Fact]
    public void A_savings_month_met_its_target_as_inicio_says_and_its_share_reads_100_only_when_met()
    {
        static YearView Saving(decimal january) => View(new(2026, 1, 1), new decimal[12],
            Planned("Ahorro", CategoryKind.Savings, YearData.Months((1, 100m)), Concept("Cuenta", Rubro("Mensual", (1, january)))));

        Assert.Equal((1, 1m, (decimal?)1m), (Saving(99.6m).Plans[0].Months, Saving(99.6m).Plans[0].Used, Saving(99.6m).SavingsTargetShare)); // 40 cents short shows as $ 0
        Assert.Equal((0, 0.99m, (decimal?)0.99m), (Saving(99.5m).Plans[0].Months, Saving(99.5m).Plans[0].Used!.Value, Saving(99.5m).SavingsTargetShare));
        Assert.Equal((YearPlanStatus.Target, 0m, (decimal?)0m), (Saving(-20m).Plans[0].Status, Saving(-20m).Plans[0].Used!.Value, Saving(-20m).SavingsTargetShare)); // took out more than it put away: none of its target
    }

    [Fact]
    public void The_cards_share_of_the_target_counts_only_the_savings_with_a_target()
    {
        var view = View(new(2026, 1, 1), new decimal[12],
            Planned("Ahorro", CategoryKind.Savings, YearData.Months((1, 100_000m)), Concept("Cuenta", Rubro("Mensual", (1, 50_000m)))),
            Planned("Fondo", CategoryKind.Savings, new decimal[12], Concept("Extra", Rubro("Extra", (1, 900_000m)))));
        var untargeted = View(new(2026, 1, 1), new decimal[12],
            Planned("Fondo", CategoryKind.Savings, new decimal[12], Concept("Extra", Rubro("Extra", (1, 900_000m)))));

        Assert.Equal(0.5m, view.SavingsTargetShare); // not 950.000 of 100.000
        Assert.Equal((YearPlanStatus.NoTarget, 0, 0), (view.Plans[1].Status, view.Plans[1].Months, view.Plans[1].OutOf));
        Assert.Null(untargeted.SavingsTargetShare);
    }

    [Fact]
    public void The_top_rubros_are_the_spending_ones_that_spent_the_most_ties_in_the_tables_order()
    {
        var view = View(new(2026, 1, 1), new decimal[12],
            Category("Hogar", CategoryKind.Spending,
                Concept("Vivienda", [.. Enumerable.Range(1, 7).Select(i => Rubro($"R{i}", (1, i * 1_000m)))]),
                Concept("Otros", Rubro("Empate", (1, 7_000m)), Rubro("Nada", (1, 0.1m), (2, -0.1m)))),
            Category("Viajes", CategoryKind.Fund, Concept("Bus", Rubro("Bus", (1, 7_000m)), Rubro("Devuelto", (1, -5_000m)))),
            Category("Ahorro", CategoryKind.Savings, Concept("Cuenta", Rubro("Mensual", (1, 99_000m)))));

        Assert.Equal(
            [("R7", "Vivienda"), ("Empate", "Otros"), ("Bus", "Bus"), ("R6", "Vivienda"), ("R5", "Vivienda"), ("R4", "Vivienda"), ("R3", "Vivienda"), ("R2", "Vivienda")],
            view.TopRubros.Select(t => (t.Row.Name, t.Concept.Name))); // 8; savings, nothing and money back left out
        Assert.Equal(("Hogar", 7_000m), (view.TopRubros[0].Category.Name, view.TopRubros[0].Row.Total));
    }
}
