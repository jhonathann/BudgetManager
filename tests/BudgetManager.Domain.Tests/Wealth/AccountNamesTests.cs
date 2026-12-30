using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class AccountNamesTests
{
    [Theory]
    [InlineData("Banco Uno", "Fondo", "BANCO UNO", "fondo", true)]
    [InlineData(null, "Casa", null, "CASA", true)]
    [InlineData("Banco Uno", "Fondo", "Banco Dos", "Fondo", false)]
    [InlineData("Banco Uno", "Fondo", null, "Fondo", false)]
    [InlineData("Banco Uno", "Fondo", "Banco Uno", "Fondó", false)] // accents count
    public void Accounts_share_a_name_within_one_institution_capitals_ignored(string? institution, string name, string? otherInstitution, string otherName, bool same)
    {
        Assert.Equal(same, AccountNames.Comparer.Equals((institution, name), (otherInstitution, otherName)));
        Assert.Equal(same ? 1 : 2, new HashSet<(string?, string)>([(institution, name), (otherInstitution, otherName)], AccountNames.Comparer).Count);
    }
}
