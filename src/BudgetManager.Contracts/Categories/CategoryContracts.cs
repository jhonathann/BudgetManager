using BudgetManager.Domain.Categories;

namespace BudgetManager.Contracts.Categories;

/// <summary>
/// A category and what's under it (D17). Lists come in the order the family set; archived items appear only when
/// asked for (<c>?includeArchived=true</c>), with <see cref="ArchivedAt"/> set. A category has a colour from the palette
/// ("#RRGGBB", <c>CategoryColors</c>) and a kind: spent each month, a fund, or savings (<see cref="CategoryKind"/>, #91).
/// </summary>
public sealed record CategoryResponse(
    Guid Id, string Name, decimal OpeningBalance, DateTimeOffset? ArchivedAt, IReadOnlyList<ConceptResponse> Concepts, string Color, CategoryKind Kind);

public sealed record ConceptResponse(Guid Id, Guid CategoryId, string Name, DateTimeOffset? ArchivedAt, IReadOnlyList<RubroResponse> Rubros);

/// <summary>A rubro, and the account it feeds when it is a savings rubro linked to one (D35, #181).</summary>
public sealed record RubroResponse(Guid Id, Guid ConceptId, string Name, DateTimeOffset? ArchivedAt, Guid? FedAccountId = null);

/// <summary>
/// A new category, or a category's new name and opening balance (the carry-over when tracking started), and its colour
/// (one of the palette's) and its kind (#91). Left out, those two keep what the category has (a new one gets the first
/// colour no active category uses, and is «Del mes»), so an app that doesn't send them yet changes neither.
/// </summary>
public sealed record CategoryRequest(string? Name, decimal? OpeningBalance, string? Color = null, CategoryKind? Kind = null);

/// <summary>A new concept or rubro: its name (the parent is in the path).</summary>
public sealed record AddTreeItemRequest(string? Name);

/// <summary>A concept's new name and category: renaming and moving are one edit (send its own category to only rename it).</summary>
public sealed record EditConceptRequest(string? Name, Guid? CategoryId);

/// <summary>
/// A rubro's new name and concept: renaming and moving are one edit (send its own concept to only rename it); and the
/// account it feeds (#181): only a rubro under a savings category, an active account whose return is followed (one
/// linked before may stay as it is), or none. Every field is sent: a missing account clears the link.
/// </summary>
public sealed record EditRubroRequest(string? Name, Guid? ConceptId, Guid? FedAccountId);

/// <summary>
/// The accounts a savings rubro can feed (#181), by name: active ones whose return is followed, and the one it feeds now
/// (<see cref="FedAccountId"/>, null for none), whatever it is now.
/// </summary>
public sealed record RubroAccountsResponse(Guid? FedAccountId, IReadOnlyList<FeedableAccountResponse> Accounts);

/// <summary>An account a savings rubro can feed (#181).</summary>
public sealed record FeedableAccountResponse(Guid Id, string Name);

/// <summary>The new order of the active items under one parent (or of the active categories): every one, once.</summary>
public sealed record TreeOrderRequest(IReadOnlyList<Guid>? Ids);
