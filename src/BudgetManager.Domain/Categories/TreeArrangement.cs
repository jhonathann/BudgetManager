namespace BudgetManager.Domain.Categories;

/// <summary>
/// Where the spreadsheet import puts one parent's children (#27, D30): each name the file lists, in its order, matched
/// with an existing child of that name (<see cref="TreeNames"/>) or new; then the existing children the file doesn't
/// list, in their own order. Positions count from 0 in that order.
/// </summary>
/// <param name="Matches">For each name the file lists, the index of the existing child it matches, or null (new).</param>
/// <param name="ExistingPositions">Each existing child's new position, by its index.</param>
public sealed record TreeArrangement(IReadOnlyList<int?> Matches, IReadOnlyList<int> ExistingPositions)
{
    /// <summary>How many of the file's names matched an existing child.</summary>
    public int Matched => Matches.Count(m => m is not null);

    /// <param name="wanted">The file's names, in its order.</param>
    /// <param name="existing">The existing children's names, in the family's order.</param>
    public static TreeArrangement Of(IReadOnlyList<string> wanted, IReadOnlyList<string> existing)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(existing);
        var positions = new int?[existing.Count];
        var matches = new int?[wanted.Count];
        for (var w = 0; w < wanted.Count; w++)
        {
            // An existing child is matched once at most, even if two of them compare alike.
            var found = Enumerable.Range(0, existing.Count).FirstOrDefault(e => positions[e] is null && TreeNames.Comparer.Equals(existing[e], wanted[w]), -1);
            if (found >= 0)
            {
                (matches[w], positions[found]) = (found, w);
            }
        }

        var next = wanted.Count;
        return new TreeArrangement(matches, [.. positions.Select(p => p ?? next++)]);
    }
}
