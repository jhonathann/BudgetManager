namespace BudgetManager.Ui.Categories;

/// <summary>What <see cref="TreeItemDialog"/> sends: the name, and the balance and parent when it asked for them.</summary>
public sealed record TreeItemValues(string Name, decimal? Balance, Guid? ParentId);

/// <summary>The places a concept or rubro can move to, and where it is now.</summary>
public sealed record ParentChoice(string Label, IReadOnlyList<(Guid Id, string Label)> Options, Guid Current);
