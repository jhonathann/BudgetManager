namespace BudgetManager.Contracts.Categories;

/// <summary>
/// A category and what's under it (D17). Lists come in the order the family set; archived items appear only when
/// asked for (<c>?includeArchived=true</c>), with <see cref="ArchivedAt"/> set.
/// </summary>
public sealed record CategoryResponse(Guid Id, string Name, decimal OpeningBalance, DateTimeOffset? ArchivedAt, IReadOnlyList<ConceptResponse> Concepts);

public sealed record ConceptResponse(Guid Id, Guid CategoryId, string Name, DateTimeOffset? ArchivedAt, IReadOnlyList<RubroResponse> Rubros);

public sealed record RubroResponse(Guid Id, Guid ConceptId, string Name, DateTimeOffset? ArchivedAt);

/// <summary>A new category, or a category's new name and opening balance (the carry-over when tracking started).</summary>
public sealed record CategoryRequest(string? Name, decimal? OpeningBalance);

/// <summary>A new concept or rubro: its name (the parent is in the path).</summary>
public sealed record AddTreeItemRequest(string? Name);

/// <summary>A concept's new name and category: renaming and moving are one edit (send its own category to only rename it).</summary>
public sealed record EditConceptRequest(string? Name, Guid? CategoryId);

/// <summary>A rubro's new name and concept: renaming and moving are one edit (send its own concept to only rename it).</summary>
public sealed record EditRubroRequest(string? Name, Guid? ConceptId);

/// <summary>The new order of the active items under one parent (or of the active categories): every one, once.</summary>
public sealed record TreeOrderRequest(IReadOnlyList<Guid>? Ids);
