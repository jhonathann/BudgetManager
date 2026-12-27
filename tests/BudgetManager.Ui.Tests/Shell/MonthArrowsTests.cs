using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// The month switcher's «Este mes» (#160, PeriodSwitcher): shown by the month on screen, counting from the month the
/// arrows move from, its place kept on this month (today is 13 December 2026).
/// </summary>
public class MonthArrowsTests : UiTestContext
{
    private static DateOnly Month(string month) => DateOnly.Parse(month + "-01", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-10", "2026-10", 2)]
    [InlineData("2025-11", "2025-11", 13)] // across a year
    [InlineData("2027-02", "2027-02", -2)] // ahead
    [InlineData("2026-10", "2026-11", 1)]  // November loading, October still shown: counted from November
    public void Este_mes_moves_as_many_months_as_it_takes_back_to_this_one(string shown, string wanted, int months)
    {
        List<int> moved = [];

        var arrows = Render<MonthArrows>(p => p.Add(a => a.Shown, Month(shown)).Add(a => a.From, Month(wanted)).Add(a => a.OnGo, moved.Add));

        var now = arrows.Find(".month-today");
        Assert.Equal(("Este mes", false, false), (now.TextContent.Trim(), now.ClassList.Contains("idle"), now.HasAttribute("aria-hidden")));
        now.Click();
        Assert.Equal([months], moved);
        Assert.Contains(JSInterop.Invocations, i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)); // the heading, as the button may hide
    }

    [Fact]
    public void On_this_month_it_keeps_its_place_unseen_so_the_arrows_dont_move()
    {
        var arrows = Render<MonthArrows>(p => p.Add(a => a.Shown, Month("2026-12")).Add(a => a.From, Month("2026-12")).Add(a => a.OnGo, _ => { }));

        var now = arrows.Find(".month-today");
        Assert.Equal((true, true, "true"), (now.ClassList.Contains("idle"), now.HasAttribute("disabled"), now.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void The_focus_moves_on_the_tap_before_the_month_loads()
    {
        var loading = new TaskCompletionSource();
        var arrows = Render<MonthArrows>(p => p.Add(a => a.Shown, Month("2026-10")).Add(a => a.From, Month("2026-10")).Add(a => a.OnGo, async _ => await loading.Task));

        arrows.Find(".month-today").Click(); // the month still loading

        Assert.Contains(JSInterop.Invocations, i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)); // never late, on a screen left meanwhile
        loading.SetResult();
    }

    [Fact]
    public void This_month_asked_for_and_still_loading_moves_nothing_more()
    {
        List<int> moved = [];
        var arrows = Render<MonthArrows>(p => p.Add(a => a.Shown, Month("2026-10")).Add(a => a.From, Month("2026-12")).Add(a => a.OnGo, moved.Add));

        Assert.DoesNotContain("idle", arrows.Find(".month-today").ClassList); // shown by the month on screen
        arrows.Find(".month-today").Click(); // October still shown, this month on its way

        Assert.Empty(moved);
    }
}
