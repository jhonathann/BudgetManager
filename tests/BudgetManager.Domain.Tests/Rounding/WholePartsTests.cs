using BudgetManager.Domain.Rounding;

namespace BudgetManager.Domain.Tests.Rounding;

public class WholePartsTests
{
    [Theory]
    [InlineData(100, new[] { 1, 1, 1 }, new[] { 34, 33, 33 })] // three alike: the earlier one gets the unit left
    [InlineData(101, new[] { 1, 1, 1 }, new[] { 34, 34, 33 })]
    [InlineData(100, new[] { 495, 505 }, new[] { 49, 51 })] // 49,5 and 50,5: on a tie the larger one
    [InlineData(10, new[] { 1, 5, 6 }, new[] { 1, 4, 5 })] // 0,83, 4,17 and 5: the one that lost the most
    [InlineData(0, new[] { 1, 1 }, new[] { 0, 0 })]
    [InlineData(100, new[] { 0, 0 }, new[] { 0, 0 })]
    [InlineData(100, new[] { -1, 0 }, new[] { 0, 0 })]
    [InlineData(100, new int[0], new int[0])]
    public void The_parts_are_whole_and_add_up(int whole, int[] weights, int[] parts) =>
        Assert.Equal(parts.Select(p => (decimal)p), WholeParts.Of(whole, [.. weights.Select(w => (decimal)w)]));

    [Fact]
    public void It_needs_weights() =>
        Assert.Equal("weights", Assert.Throws<ArgumentNullException>(() => WholeParts.Of(1m, null!)).ParamName);
}
