using BudgetManager.Domain.Categories;

namespace BudgetManager.Ui.Categories;

/// <summary>A category's coloured dot (budget.css's <c>.category-dot</c>), on Categorías and Inicio (#91).</summary>
public static class CategoryDot
{
    /// <summary>The dot's style: its colour only from the palette; anything else gets the plain dot.</summary>
    public static string? Swatch(string color) => CategoryColors.Palette.Contains(color) ? $"--swatch: {color}" : null;
}
