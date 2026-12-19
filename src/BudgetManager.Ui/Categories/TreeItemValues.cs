namespace BudgetManager.Ui.Categories;

/// <summary>What <see cref="TreeItemDialog"/> returns: the name, the opening balance (categories) and the parent (moves).</summary>
public sealed record TreeItemValues(string Name, decimal Balance, Guid ParentId);
