using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;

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
    [InlineData("100000", "100000", "100000.49", CategoryStatus.NearLimit)] // less than half a peso over: shows $ 0, not overspent
    [InlineData("100000", "100000", "100000.5", CategoryStatus.Over)] // half a peso: shows as -$ 1, overspent
    [InlineData("100000", "100000", "101000", CategoryStatus.Over)]
    [InlineData("0", "-0.49", "0", CategoryStatus.Idle)] // came in less than half a peso behind: nothing owed
    [InlineData("0", "-0.5", "0", CategoryStatus.Over)]
    [InlineData("0", "-50000", "0", CategoryStatus.Over)] // came in overspent: over before spending anything
    [InlineData("0", "0", "10000", CategoryStatus.Over)] // nothing available, something spent
    [InlineData("0", "0", "0", CategoryStatus.Idle)]
    [InlineData("100000", "120000", "100000", CategoryStatus.OnTrack)] // 83 % of what was available, though the target is reached
    public void A_del_mes_category_is_over_near_its_limit_on_track_or_idle(string target, string available, string spent, CategoryStatus expected) =>
        Assert.Equal(expected, CategoryStatuses.Of(Parse(target), Parse(available), Parse(spent), CategoryKind.Spending));

    [Theory]
    [InlineData("500000", "500000", "0", CategoryStatus.Idle)]
    [InlineData("500000", "500000", "-1000", CategoryStatus.Idle)]
    [InlineData("500000", "500000", "499999.99", CategoryStatus.GoalMet)] // a centavo short: shows as met
    [InlineData("500000", "500000", "499999", CategoryStatus.OnTrack)] // a peso short: no limit to be near, still to go
    [InlineData("500000", "500000", "500000", CategoryStatus.GoalMet)]
    [InlineData("532793.13", "532793.13", "532793", CategoryStatus.GoalMet)] // short by less than half a peso: shows as met
    [InlineData("532793.5", "532793.5", "532793", CategoryStatus.OnTrack)] // half a peso short: still to go
    [InlineData("500000", "500000", "700000", CategoryStatus.GoalMet)] // more than available: still good, never over
    [InlineData("500000", "-100000", "200000", CategoryStatus.OnTrack)] // came in short: over what was available, below its target
    [InlineData("0", "0", "10000", CategoryStatus.GoalMet)] // no target: anything put away meets it
    public void A_savings_category_meets_its_goal_at_its_target_and_is_never_over(string target, string available, string spent, CategoryStatus expected) =>
        Assert.Equal(expected, CategoryStatuses.Of(Parse(target), Parse(available), Parse(spent), CategoryKind.Savings));

    [Theory]
    [InlineData("100000", "100000", "0", CategoryStatus.Idle)]
    [InlineData("100000", "100000", "-5000", CategoryStatus.Idle)]
    [InlineData("100000", "100000", "99000", CategoryStatus.OnTrack)] // 99 %: never near a limit
    [InlineData("100000", "100000", "100000", CategoryStatus.OnTrack)] // all it had
    [InlineData("100000", "100000", "100000.49", CategoryStatus.OnTrack)] // less than half a peso more: not overspent
    [InlineData("100000", "100000", "100000.5", CategoryStatus.Over)] // shows as a peso more than it had: overspent
    [InlineData("0", "-50000", "0", CategoryStatus.Over)] // came in overspent
    [InlineData("100000", "600000", "500000", CategoryStatus.OnTrack)] // spending what it built up
    public void A_fund_is_over_only_once_it_spends_more_than_it_has(string target, string available, string spent, CategoryStatus expected) =>
        Assert.Equal(expected, CategoryStatuses.Of(Parse(target), Parse(available), Parse(spent), CategoryKind.Fund));

    [Theory]
    [InlineData("-0.5", true)]
    [InlineData("-0.49", false)]
    [InlineData("0", false)]
    [InlineData("-56000", true)]
    public void What_is_left_is_short_once_it_shows_as_at_least_a_peso_below_0(string remaining, bool shortBy) =>
        Assert.Equal(shortBy, CategoryStatuses.IsShort(Parse(remaining)));

    [Theory]
    [InlineData("0.49", true)]
    [InlineData("-0.49", true)]
    [InlineData("0", true)]
    [InlineData("0.5", false)]
    [InlineData("-0.5", false)]
    public void Under_half_a_peso_either_way_shows_as_none(string difference, bool none) =>
        Assert.Equal(none, CategoryStatuses.ShowsAsNone(Parse(difference)));

    private static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
