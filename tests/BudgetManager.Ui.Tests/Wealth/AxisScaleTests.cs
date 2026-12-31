using BudgetManager.Ui.Wealth;

namespace BudgetManager.Ui.Tests.Wealth;

/// <summary>A chart's Y axis (D35, #203): round figures around the values, as few as can be read. Made-up amounts (D12).</summary>
public class AxisScaleTests
{
    public static TheoryData<decimal, decimal, decimal[]> Scales => new()
    {
        { 50_000_000m, 88_600_000m, [50_000_000m, 60_000_000m, 70_000_000m, 80_000_000m, 90_000_000m] }, // 9,65 M apart: 10
        { 101_000_000m, 109_000_000m, [100_000_000m, 102_000_000m, 104_000_000m, 106_000_000m, 108_000_000m, 110_000_000m] }, // 2 M apart, exactly
        { 1_000m, 1_100m, [1_000m, 1_050m, 1_100m] }, // 25 apart: 50
        { 0m, 4m, [0m, 1m, 2m, 3m, 4m] },
        { 0m, 0.5m, [0m, 1m] }, // no finer than a peso
        { 1_000_100m, 1_000_300m, [1_000_000m, 1_001_000m] }, // nor, from a million up, than a thousand: "1 M", "1,001 M"
        { -1_000_300m, -1_000_100m, [-1_001_000m, -1_000_000m] },
        { -3_000_000m, 5_000_000m, [-4_000_000m, -2_000_000m, 0m, 2_000_000m, 4_000_000m, 6_000_000m] }, // what is owed, then not
    };

    [Theory]
    [MemberData(nameof(Scales))]
    public void Its_ticks_are_round_figures_around_the_values(decimal low, decimal high, decimal[] ticks)
    {
        var scale = AxisScale.Around(low, high);

        Assert.Equal(ticks, scale.Ticks);
        Assert.Equal((ticks[0], ticks[^1]), (scale.Low, scale.High));
    }

    [Fact]
    public void A_value_sits_between_the_ends()
    {
        var scale = AxisScale.Around(100m, 200m);

        Assert.Equal((0d, 0.25d, 1d), (scale.At(100m), scale.At(125m), scale.At(200m)));
    }

    [Fact]
    public void One_value_has_one_tick_in_the_middle()
    {
        var scale = AxisScale.Around(5_000_000m, 5_000_000m);

        Assert.Equal([5_000_000m], scale.Ticks);
        Assert.Equal(0.5, scale.At(5_000_000m));
    }
}
