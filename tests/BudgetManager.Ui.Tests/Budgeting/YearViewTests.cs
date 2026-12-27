using BudgetManager.Contracts.Budgeting;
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

    private static decimal[] Months(params (int Month, decimal Amount)[] amounts)
    {
        var months = new decimal[12];
        foreach (var (month, amount) in amounts)
        {
            months[month - 1] = amount;
        }

        return months;
    }

    private static RubroYearResponse Rubro(string name, params (int Month, decimal Amount)[] amounts) =>
        new(Guid.CreateVersion7(), name, false, Months(amounts));

    private static ConceptYearResponse Concept(string name, params RubroYearResponse[] rubros) =>
        new(Guid.CreateVersion7(), name, false, Sum(rubros.Select(r => r.Spent)), rubros);

    private static CategoryYearResponse Category(string name, CategoryKind kind, params ConceptYearResponse[] concepts) =>
        new(Guid.CreateVersion7(), name, false, "#7FB2FF", kind, new decimal[12], Sum(concepts.Select(c => c.Spent)), concepts);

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
        var view = View(new(2026, 1, 1), Months((1, 2_000_000m), (2, 2_000_000m)),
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
}
