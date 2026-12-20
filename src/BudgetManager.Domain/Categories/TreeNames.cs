namespace BudgetManager.Domain.Categories;

/// <summary>
/// How tools outside the database compare the tree's names (the spreadsheet import's reader and its apply step, #27):
/// upper and lower case alike, accents counting ("Café" next to "Cafe" is fine), like the database's collation
/// (data-model.md). Ordinary names compare the same both ways; the database's unique indexes stay the judge for the
/// rest (on a server without ICU, a name written with a separate accent mark looks equal to the database only).
/// </summary>
public static class TreeNames
{
    public static readonly StringComparer Comparer = StringComparer.InvariantCultureIgnoreCase;
}
