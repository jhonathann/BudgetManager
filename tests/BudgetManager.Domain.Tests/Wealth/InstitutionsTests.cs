using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class InstitutionsTests
{
    [Fact]
    public void Accounts_are_grouped_by_institution_ignoring_capitals_by_name_and_the_ones_without_one_last()
    {
        // Made-up names (D12): (account, institution), in the accounts' order.
        (string Account, string? Institution)[] accounts =
            [("A", "Zeta"), ("B", null), ("C", "fondora"), ("D", "Fondora"), ("E", "Banco"), ("F", null), ("G", "Ávila")];

        var groups = Institutions.Grouped(accounts, a => a.Institution).ToList();

        Assert.Equal([("Ávila", "G"), ("Banco", "E"), ("fondora", "C D"), ("Zeta", "A"), (null, "B F")], // an accent sorts with its letter
            groups.Select(g => (g.Key, string.Join(' ', g.Select(a => a.Account)))));
    }

    [Theory]
    [InlineData("Fondora", "FONDORA", true)]
    [InlineData("Café", "Cafe", false)] // accents count
    public void Institutions_differing_only_in_capitals_are_the_same(string one, string other, bool same)
    {
        Assert.Equal(same, Institutions.Comparer.Equals(one, other));
    }
}
