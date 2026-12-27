using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>The month switcher's «Este mes» (#160): as many months as it takes back to this one (today is 13 December 2026).</summary>
public class MonthArrowsTests : UiTestContext
{
    [Theory]
    [InlineData("2026-12-01", null)]  // this month: no button
    [InlineData("2026-10-01", 2)]
    [InlineData("2025-11-01", 13)]   // across a year
    [InlineData("2027-02-01", -2)]   // ahead
    public void Este_mes_moves_as_many_months_as_it_takes_back_to_this_one(string wanted, int? months)
    {
        List<int> moved = [];
        var month = DateOnly.Parse(wanted, System.Globalization.CultureInfo.InvariantCulture);

        var arrows = Render<MonthArrows>(p => p.Add(a => a.Shown, month).Add(a => a.Wanted, month).Add(a => a.OnGo, moved.Add));

        if (months is null)
        {
            Assert.Empty(arrows.FindAll(".month-today"));
            return;
        }

        Assert.Equal("Este mes", arrows.Find(".month-today").TextContent.Trim());
        arrows.Find(".month-today").Click();
        Assert.Equal([months.Value], moved);
    }
}
