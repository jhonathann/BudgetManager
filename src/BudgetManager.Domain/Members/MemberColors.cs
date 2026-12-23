using BudgetManager.Domain.Colors;

namespace BudgetManager.Domain.Members;

/// <summary>
/// The colours a member can have (#91): the person's avatar, their share of the month's income, their card in the
/// income form. The design's four person colours, then four of the category palette's free ones. New members, and the
/// existing ones when colours came in, take them in this order (<see cref="FirstFree"/>), so up to eight start apart;
/// each member then picks their own (or an admin sets it from Familia), any of them, even one someone else has. The household («Hogar», no member) has <see cref="Household"/>, which no
/// member can have.
/// </summary>
public static class MemberColors
{
    /// <summary>The palette, in the order members take it.</summary>
    public static IReadOnlyList<string> Palette { get; } =
    [
        "#5BD46A", "#B69CFF", "#7FB2FF", "#F5C451", "#FF9F6B", "#6FD6A8", "#FF7FA8", "#9CC3FF",
    ];

    /// <summary>The household's colour: a muted grey-green, apart from every member's.</summary>
    public const string Household = "#819683";

    /// <summary>The colour as stored (upper case), or a refusal naming the request field when it isn't in the palette.</summary>
    /// <param name="color">The colour asked for, e.g. <c>#5bd46a</c>.</param>
    /// <param name="field">The request field it came from.</param>
    public static string Valid(string? color, string field) => Palettes.Valid(Palette, color, field, "member");

    /// <summary>
    /// The colour a new member gets: the first in the palette that no member in <paramref name="used"/> has; with all of
    /// them used, the palette starts again (the 9th member gets the first colour).
    /// </summary>
    /// <param name="used">The colours of the active members.</param>
    public static string FirstFree(IReadOnlyCollection<string> used) => Palettes.FirstFree(Palette, used);
}
