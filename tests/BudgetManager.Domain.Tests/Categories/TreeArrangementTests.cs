using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Tests.Categories;

/// <summary>Where the spreadsheet import puts one parent's children (#27, D30). Names are made up (D12).</summary>
public class TreeArrangementTests
{
    [Fact]
    public void The_file_s_names_come_first_in_its_order_then_the_others_in_theirs()
    {
        var arrangement = TreeArrangement.Of(["Hogar", "Ahorros", "Salud"], ["Viajes", "ahorros", "Regalos", "HOGAR"]);

        Assert.Equal([3, 1, null], arrangement.Matches);
        Assert.Equal([3, 1, 4, 0], arrangement.ExistingPositions); // Viajes 3, ahorros 1, Regalos 4, HOGAR 0
        Assert.Equal(2, arrangement.Matched);
    }

    [Fact]
    public void Accents_count_and_case_does_not()
    {
        var arrangement = TreeArrangement.Of(["Educación", "CAFÉ"], ["Educacion", "café"]);

        Assert.Equal([null, 1], arrangement.Matches);
        Assert.Equal([2, 1], arrangement.ExistingPositions);
    }

    [Fact]
    public void An_existing_child_is_matched_once_at_most()
    {
        var arrangement = TreeArrangement.Of(["Hogar", "hogar"], ["HOGAR"]);

        Assert.Equal([0, null], arrangement.Matches);
        Assert.Equal([0], arrangement.ExistingPositions);
        Assert.Equal(1, arrangement.Matched);
    }

    [Fact]
    public void Nothing_wanted_keeps_the_existing_order_and_nothing_existing_makes_everything_new()
    {
        Assert.Equal([0, 1], TreeArrangement.Of([], ["Viajes", "Regalos"]).ExistingPositions);
        var allNew = TreeArrangement.Of(["Hogar", "Ahorros"], []);
        Assert.Equal([null, null], allNew.Matches);
        Assert.Equal(0, allNew.Matched);
    }

    [Fact]
    public void Both_lists_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => TreeArrangement.Of(null!, []));
        Assert.Throws<ArgumentNullException>(() => TreeArrangement.Of([], null!));
    }
}
