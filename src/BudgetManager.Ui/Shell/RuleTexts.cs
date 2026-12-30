using BudgetManager.Domain.Refusals;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The shared rules (<c>Domain/Refusals</c>, D25) as the screens say them, in Spanish (D28), built from the rules' own
/// limits where they have one as a value (<see cref="Names"/>, <see cref="Notes"/>, <see cref="Dates.Earliest"/>); the
/// rest is written to match. A form checks the rule itself before sending; the server's refusal reads the same.
/// </summary>
public static class RuleTexts
{
    public static readonly string Name = $"El nombre debe tener entre 1 y {Names.MaxLength} caracteres, sin caracteres invisibles.";

    /// <summary><see cref="Names"/> for an optional field, e.g. "La institución tiene hasta 100 caracteres, sin caracteres invisibles.".</summary>
    public static string NameRule(string field) => $"{field} tiene hasta {Names.MaxLength} caracteres, sin caracteres invisibles.";

    /// <summary><see cref="Amounts"/>: 2 decimals, 12 digits before them.</summary>
    public const string Amount = "Hasta 2 decimales y 12 cifras.";

    public static readonly string Date =
        $"Una fecha desde el {Dates.Earliest.ToString("d 'de' MMMM 'de' yyyy", Formats.Spanish)} hasta un año después de hoy.";

    /// <summary><see cref="Dates.ValidUntilToday"/>: what has happened (an account's record, D35).</summary>
    public static readonly string DateUntilToday =
        $"Una fecha desde el {Dates.Earliest.ToString("d 'de' MMMM 'de' yyyy", Formats.Spanish)} hasta hoy.";

    public static readonly string Note = NoteRule("La nota");

    /// <summary><see cref="Notes"/> for a field, e.g. "El comercio tiene hasta 200 caracteres, sin caracteres invisibles.".</summary>
    public static string NoteRule(string field) => $"{field} tiene hasta {Notes.MaxLength} caracteres, sin caracteres invisibles.";
}
