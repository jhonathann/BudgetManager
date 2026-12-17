using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Categories;

public class TreeOrderTests
{
    private static readonly Guid A = Guid.CreateVersion7();
    private static readonly Guid B = Guid.CreateVersion7();
    private static readonly Guid C = Guid.CreateVersion7();

    [Fact]
    public void Every_active_item_once_in_any_order_is_accepted()
    {
        TreeOrder.Check([A, B, C], [C, A, B]);
        TreeOrder.Check([], []);
    }

    // Named cases rather than lists of ids, so every case is its own test (the runner can't serialize Guids).
    [Theory]
    [InlineData("one missing")]          // added meanwhile
    [InlineData("one twice")]
    [InlineData("one twice, one missing")] // as many, but not the same ones
    [InlineData("one not here")]         // archived or moved meanwhile
    public void Anything_else_is_refused_as_a_changed_list(string wrong)
    {
        Guid[] requested = wrong switch
        {
            "one missing" => [A, B],
            "one twice" => [A, B, C, C],
            "one twice, one missing" => [A, B, B],
            _ => [A, B, Guid.Empty],
        };

        var refusal = Assert.Throws<ConflictException>(() => TreeOrder.Check([A, B, C], requested));

        Assert.Null(refusal.Field);
    }

    [Fact]
    public void Both_lists_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => TreeOrder.Check(null!, []));
        Assert.Throws<ArgumentNullException>(() => TreeOrder.Check([], null!));
    }
}
