using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Shell;

/// <summary>A person's colour on screen (#91): a member's own (<see cref="MemberColors"/>), or the household's.</summary>
public static class PersonColors
{
    /// <summary>
    /// The style giving a person's colour to their avatar, card or share: a member's palette colour, or the household's;
    /// anything else gets the plain look.
    /// </summary>
    public static string? Swatch(string? color) =>
        color is not null && (MemberColors.Palette.Contains(color) || color == MemberColors.Household) ? $"--swatch: {color}" : null;
}
