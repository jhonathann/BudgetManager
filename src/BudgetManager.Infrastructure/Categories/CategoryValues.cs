using BudgetManager.Domain.Categories;

namespace BudgetManager.Infrastructure.Categories;

/// <summary>
/// What a category is added or edited with. <see cref="Color"/> and <see cref="Kind"/> may be left out (null): an
/// edit then keeps them, and an add gives the first free colour and «Del mes» (<see cref="CategoryKind.Spending"/>, #91).
/// </summary>
public sealed record CategoryValues(string? Name, decimal OpeningBalance, string? Color = null, CategoryKind? Kind = null);
