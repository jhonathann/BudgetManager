namespace BudgetManager.Ui.Categories;

/// <summary>
/// What <see cref="TreeItemDialog"/> sends: the name, and the balance, colour, savings flag and parent when it asked for
/// them.
/// </summary>
public sealed record TreeItemValues(string Name, decimal? Balance, Guid? ParentId, string? Color = null, bool? IsSavings = null);

/// <summary>The places a concept or rubro can move to, and where it is now.</summary>
public sealed record ParentChoice(string Label, IReadOnlyList<(Guid Id, string Label)> Options, Guid Current);

/// <summary>A category's colour and whether it is a savings category, to start the dialog from (#91).</summary>
public sealed record CategoryLook(string Color, bool IsSavings);
