using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Budgeting;

public class AllocationSharesTests
{
    private static readonly Guid Food = Guid.CreateVersion7();
    private static readonly Guid Home = Guid.CreateVersion7();
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);

    [Theory]
    [InlineData("0")]
    [InlineData("0.0001")]
    [InlineData("0.3525")]
    [InlineData("1")]
    public void A_percentage_from_0_to_100_with_2_decimals_is_a_share(string typed)
    {
        var share = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(AllocationShares.IsValid(share));
        Assert.Equal(share, AllocationShares.Valid(share, "shares"));
    }

    [Theory]
    [InlineData("-0.0001")]
    [InlineData("1.0001")]
    [InlineData("0.35255")]
    public void Anything_else_is_refused_at_its_field(string typed)
    {
        var share = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(AllocationShares.IsValid(share));
        var refusal = Assert.Throws<InvalidValueException>(() => AllocationShares.Valid(share, "shares"));
        Assert.Equal("shares", refusal.Field);
    }

    [Fact]
    public void A_saved_month_has_its_own_shares_and_later_ones_follow_the_last_saved()
    {
        BudgetAllocation[] saved =
        [
            new() { Month = November, CategoryId = Food, Share = 0.6m },
            new() { Month = November, CategoryId = Home, Share = 0.4m },
            new() { Month = December, CategoryId = Food, Share = 1m },
        ];

        var october = AllocationShares.InForce(saved, new(2026, 10, 1));
        var november = AllocationShares.InForce(saved, November);
        var december = AllocationShares.InForce(saved, December);
        var march = AllocationShares.InForce(saved, new(2027, 3, 1));

        Assert.Equal(((DateOnly?)null, 0), (october.From, october.Shares.Count));
        Assert.Equal((November, 0.6m, 0.4m), (november.From!.Value, november.Shares[Food], november.Shares[Home]));
        Assert.Equal((December, 1m, false), (december.From!.Value, december.Shares[Food], december.Shares.ContainsKey(Home))); // left out: none
        Assert.Equal((December, 1), (march.From!.Value, march.Shares.Count));
    }

    [Theory]
    [InlineData("0.3", "0.3", true)]
    [InlineData("0", "0.3", true)]
    [InlineData("0", "0", true)]
    [InlineData("0.2", "0.3", false)]
    [InlineData("0.1", "0", false)]
    public void An_archived_category_keeps_its_share_or_drops_to_0(string share, string had, bool may) =>
        Assert.Equal(may, AllocationShares.ArchivedMayHave(Parse(share), Parse(had)));

    [Theory]
    [InlineData("8520000", "0.35", "2982000")]
    [InlineData("1000.10", "0.3333", "333.33")]   // 333.333333: to the cent
    [InlineData("0.10", "0.05", "0.01")]          // 0.005: a half cent goes up
    [InlineData("0.30", "0.05", "0.02")]          // 0.015: up, not to the even cent
    [InlineData("0", "0.5", "0")]
    public void A_target_is_income_times_share_to_the_cent_with_halves_up(string income, string share, string target) =>
        Assert.Equal(Parse(target), AllocationShares.Target(Parse(income), Parse(share)));

    [Theory]
    [InlineData(true, "0.35", "0.3", "0.25", "0.1")]
    [InlineData(false, "0.35", "0.3", "0.25")]
    [InlineData(false, "0.6", "0.5")]
    [InlineData(false)]
    public void Shares_add_up_to_whole_only_at_exactly_100(bool whole, params string[] shares) =>
        Assert.Equal(whole, AllocationShares.AddUpToWhole(shares.Select(Parse)));

    [Fact]
    public void The_saved_shares_are_required() =>
        Assert.Equal("saved", Assert.Throws<ArgumentNullException>(() => AllocationShares.InForce(null!, December)).ParamName);

    private static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
