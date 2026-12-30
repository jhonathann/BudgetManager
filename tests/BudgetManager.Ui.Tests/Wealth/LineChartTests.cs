using BudgetManager.Ui.Wealth;
using Microsoft.AspNetCore.Components;

namespace BudgetManager.Ui.Tests.Wealth;

/// <summary>The chart of months on «Patrimonio»'s cards (D35, #179, #180), on its own. Made-up amounts (D12).</summary>
public class LineChartTests : UiTestContext
{
    private sealed record Point(DateOnly Month, decimal Value, decimal PutIn);

    private static readonly LineSeries<Point>[] TwoLines = [new("Valor", p => p.Value), new("Aportado", p => p.PutIn, LineLook.Reference)];

    private static Point[] Months(int count, decimal step = 100m) =>
        [.. Enumerable.Range(0, count).Select(i => new Point(new DateOnly(2026, 1, 1).AddMonths(i), 1_000m + (i * step), 1_000m))];

    [Fact]
    public void Each_line_has_its_look_points_and_name_and_only_the_main_one_its_area()
    {
        var chart = Chart(Months(3), TwoLines);

        Assert.Single(chart.FindAll(".line-chart-area"));
        Assert.Equal(["line-chart-main", "line-chart-reference"], chart.FindAll(".line-chart-line").Select(l => l.ClassList.Single(c => c != "line-chart-line")));
        Assert.Equal(3, chart.FindAll(".line-chart-point.line-chart-main").Count);
        Assert.Equal(3, chart.FindAll(".line-chart-point.line-chart-reference").Count);
        Assert.Equal(["Valor", "Aportado"], chart.FindAll(".line-chart-legend span").Select(s => s.TextContent));
        Assert.Equal("line-chart-reference", chart.FindAll(".line-chart-legend span")[1].ClassName);
        Assert.Equal("Pasa el mouse por un mes, o usa Tab y las flechas, para ver sus cifras", chart.Find(".line-chart-hint").TextContent);
    }

    [Fact]
    public void One_line_needs_no_legend()
    {
        var chart = Chart(Months(3), [TwoLines[0]]);

        Assert.Empty(chart.FindAll(".line-chart-legend"));
        Assert.Single(chart.FindAll(".line-chart-line"));
    }

    [Fact]
    public void One_month_is_a_point_in_the_middle_with_no_line()
    {
        var chart = Chart(Months(1), TwoLines);

        Assert.Empty(chart.FindAll(".line-chart-line, .line-chart-area"));
        Assert.All(chart.FindAll(".line-chart-point"), p => Assert.Equal(("320", "75"), (p.GetAttribute("cx"), p.GetAttribute("cy"))));
    }

    [Fact]
    public void Every_line_is_on_one_scale_and_equal_values_sit_in_the_middle()
    {
        var chart = Chart(Months(2, step: 0m), TwoLines); // 1.000 everywhere

        Assert.All(chart.FindAll(".line-chart-point"), p => Assert.Equal("75", p.GetAttribute("cy")));

        chart = Chart(Months(2), TwoLines); // the value goes 1.000 to 1.100, what was put in stays at 1.000
        var main = chart.FindAll(".line-chart-point.line-chart-main").Select(p => p.GetAttribute("cy")).ToList();
        var reference = chart.FindAll(".line-chart-point.line-chart-reference").Select(p => p.GetAttribute("cy")).ToList();
        Assert.Equal(["140", "10"], main); // the lowest at the bottom, the highest at the top
        Assert.Equal(["140", "140"], reference);
    }

    [Fact]
    public void Hovering_a_month_shows_its_figures_until_the_mouse_leaves()
    {
        var chart = Chart(Months(3), TwoLines);

        chart.FindAll(".line-chart-hit")[1].MouseEnter();

        Assert.Equal("Febrero de 2026 1100", Clean(chart.Find(".line-chart-tip").TextContent));
        Assert.Equal(2, chart.FindAll(".line-chart-point.shown").Count); // each line's point that month
        chart.Find(".line-chart").MouseLeave();
        Assert.Empty(chart.FindAll(".line-chart-tip"));
    }

    [Fact]
    public void The_slider_goes_month_by_month_from_the_latest_saying_each_one()
    {
        var chart = Chart(Months(3), TwoLines);
        var slider = chart.Find(".line-chart-slider");
        Assert.Equal(("Valor mes a mes", "2026-03-01"), (slider.GetAttribute("aria-label"), slider.GetAttribute("aria-valuetext")));

        slider.Focus();
        Assert.Contains("Marzo de 2026", chart.Find(".line-chart-tip").TextContent, StringComparison.Ordinal);
        chart.Find(".line-chart-slider").Input("0");
        Assert.Equal("2026-01-01", chart.Find(".line-chart-slider").GetAttribute("aria-valuetext"));
        chart.Find(".line-chart-slider").Input("7"); // beyond the months: nothing moves
        chart.Find(".line-chart-slider").Input("x");
        Assert.Equal("0", chart.Find(".line-chart-slider").GetAttribute("value"));
        chart.Find(".line-chart-slider").Blur();
        Assert.Empty(chart.FindAll(".line-chart-tip"));
    }

    [Fact]
    public void A_month_shown_stays_where_it_is_or_goes_when_the_months_change()
    {
        var points = Months(15);
        var chart = Chart(points, TwoLines);
        chart.FindAll(".line-chart-hit")[14].MouseEnter(); // March 2027

        chart.Render(ps => ps.Add(c => c.Points, points[3..])); // April 2026 on: March 2027 is still there
        Assert.Contains("Marzo de 2027", chart.Find(".line-chart-tip").TextContent, StringComparison.Ordinal);
        chart.Render(ps => ps.Add(c => c.Points, points[..3])); // January to March 2026: not any more
        Assert.Empty(chart.FindAll(".line-chart-tip"));
    }

    [Fact]
    public void Up_to_13_months_each_has_its_name_and_beyond_only_each_january_its_year()
    {
        Assert.Equal(["Ene", "Feb", "Mar"], Chart(Months(3), TwoLines).FindAll(".line-chart-months span").Select(s => s.TextContent));

        var labels = Chart(Months(15), TwoLines).FindAll(".line-chart-months span").Select(s => s.TextContent).ToList();
        Assert.Equal(("2026", "2027"), (labels[0], labels[12]));
        Assert.Equal(2, labels.Count(l => l.Length > 0));
    }

    private IRenderedComponent<LineChart<Point>> Chart(IReadOnlyList<Point> points, IReadOnlyList<LineSeries<Point>> lines) =>
        Render<LineChart<Point>>(ps => ps
            .Add(c => c.Points, points)
            .Add(c => c.Month, p => p.Month)
            .Add(c => c.Lines, lines)
            .Add(c => c.Label, "Valor mes a mes")
            .Add(c => c.Spoken, p => p.Month.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
            .Add(c => c.Tip, p => (RenderFragment)(b => b.AddContent(0, p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
}
