namespace BudgetManager.Domain.Wealth;

/// <summary>
/// How tools outside the database tell accounts apart by name (the wealth history's reader and its apply step, #182):
/// one name an institution, capitals ignored in both, the accounts without an institution counting as one institution's.
/// The database's unique index stays the judge for the rest, as for <see cref="Categories.TreeNames"/>.
/// </summary>
public static class AccountNames
{
    public static readonly IEqualityComparer<(string? Institution, string Name)> Comparer =
        EqualityComparer<(string? Institution, string Name)>.Create(
            (a, b) => Institutions.Comparer.Equals(a.Institution, b.Institution) && StringComparer.OrdinalIgnoreCase.Equals(a.Name, b.Name),
            a => StringComparer.OrdinalIgnoreCase.GetHashCode(a.Name));
}
