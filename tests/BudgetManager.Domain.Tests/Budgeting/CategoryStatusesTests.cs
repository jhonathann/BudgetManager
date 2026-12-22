using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Domain.Tests.Budgeting;

public class CategoryStatusesTests
{
    [Theory]
    [InlineData("100000", "100000", "0", CategoryStatus.Idle)]
    [InlineData("100000", "100000", "-5000", CategoryStatus.Idle)] // refunds outweigh what was spent
    [InlineData("100000", "100000", "0.01", CategoryStatus.OnTrack)]
    [InlineData("100000", "100000", "84999.99", CategoryStatus.OnTrack)]
    [InlineData("100000", "100000", "85000", CategoryStatus.NearLimit)] // 85 % on the dot
    [InlineData("100000", "100000", "100000", CategoryStatus.NearLimit)] // all spent, nothing over
    [InlineData("100000", "100000", "100000.01", CategoryStatus.Over)]
    [InlineData("0", "-50000", "0", CategoryStatus.Over)] // came in overspent: over before spending anything
    [InlineData("0", "0", "10000", CategoryStatus.Over)] // nothing available, something spent
    [InlineData("0", "0", "0", CategoryStatus.Idle)]
    [InlineData("100000", "120000", "100000", CategoryStatus.OnTrack)] // 83 % of what was available, though the target is reached
    public void An_ordinary_category_is_over_near_its_limit_on_track_or_idle(string target, string available, string spent, CategoryStatus expected) =>
        Assert.Equal(expected, CategoryStatuses.Of(Parse(target), Parse(available), Parse(spent), isSavings: false));

    [Theory]
    [InlineData("500000", "500000", "0", CategoryStatus.Idle)]
    [InlineData("500000", "500000", "-1000", CategoryStatus.Idle)]
    [InlineData("500000", "500000", "499999.99", CategoryStatus.OnTrack)] // 99 %: no limit to be near
    [InlineData("500000", "500000", "500000", CategoryStatus.GoalMet)]
    [InlineData("500000", "500000", "700000", CategoryStatus.GoalMet)] // more than available: still good, never over
    [InlineData("500000", "-100000", "200000", CategoryStatus.OnTrack)] // came in short: over what was available, below its target
    [InlineData("0", "0", "10000", CategoryStatus.GoalMet)] // no target: anything put away meets it
    public void A_savings_category_meets_its_goal_at_its_target_and_is_never_over(string target, string available, string spent, CategoryStatus expected) =>
        Assert.Equal(expected, CategoryStatuses.Of(Parse(target), Parse(available), Parse(spent), isSavings: true));

    private static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
