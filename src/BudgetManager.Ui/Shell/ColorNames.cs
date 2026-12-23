using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The name of each colour a category or member can have (<see cref="CategoryColors"/>; <see cref="MemberColors"/> takes
/// its colours from the same ones), for screen readers (#91).
/// </summary>
public static class ColorNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["#5BD46A"] = "Verde",
        ["#8FA3B8"] = "Gris azulado",
        ["#A6EBAE"] = "Verde claro",
        ["#7FB2FF"] = "Azul",
        ["#F49AC1"] = "Rosa",
        ["#5FD4D0"] = "Turquesa",
        ["#B69CFF"] = "Lila",
        ["#F5C451"] = "Amarillo",
        ["#FF9F6B"] = "Naranja",
        ["#E8E27A"] = "Limón",
        ["#6FD6A8"] = "Menta",
        ["#9CC3FF"] = "Azul cielo",
        ["#E6A6FF"] = "Lavanda",
        ["#FF7FA8"] = "Fucsia",
    };

    /// <summary>The colour's name ("Color" for one outside the palette).</summary>
    public static string Of(string color) => Names.GetValueOrDefault(color.ToUpperInvariant(), "Color");
}
