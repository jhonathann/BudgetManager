using BudgetManager.Domain.Categories;

namespace BudgetManager.Ui.Categories;

/// <summary>What <see cref="TreeItemDialog"/> sends: the name, and a category's fields or the parent when it asked for them.</summary>
public sealed record TreeItemValues(string Name, CategoryFields? Category, Guid? ParentId, Guid? AccountId = null);

/// <summary>A category's opening balance, colour and kind (#91), as the dialog starts from or sends them.</summary>
public sealed record CategoryFields(decimal Balance, string Color, CategoryKind Kind);

/// <summary>
/// The accounts a savings rubro can feed (D35, #181: active ones whose return is followed, and the one it feeds now), by
/// id and name; the one it feeds now (none: null); and the places (concepts) under a savings category, where the field shows.
/// </summary>
public sealed record AccountChoice(IReadOnlyList<(Guid Id, string Name)> Options, Guid? Current, IReadOnlySet<Guid> SavingsPlaces);

/// <summary>The places a concept or rubro can move to, and where it is now.</summary>
public sealed record ParentChoice(string Label, IReadOnlyList<(Guid Id, string Label)> Options, Guid Current);
