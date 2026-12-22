namespace BudgetManager.Infrastructure.Categories;

/// <summary>
/// What a category is added or edited with. <see cref="Color"/> and <see cref="IsSavings"/> may be left out (null): an
/// edit then keeps them, and an add gives the first free colour and not savings (#91).
/// </summary>
public sealed record CategoryValues(string? Name, decimal OpeningBalance, string? Color = null, bool? IsSavings = null);
