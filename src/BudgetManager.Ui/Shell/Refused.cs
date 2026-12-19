using System.Net;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// What to tell the person when a change was refused, and whether the screen reloads (D29): a refusal about a
/// field they typed is shown at that field; "gone" or "changed meanwhile" reloads, since trying again as it was
/// can't work.
/// </summary>
/// <param name="Message">The Spanish text to show.</param>
/// <param name="Reload">Whether the data changed meanwhile, so the screen reloads.</param>
/// <param name="Field">The request field it is about (as on the wire), when it is about one.</param>
public sealed record Refused(string Message, bool Reload, string? Field)
{
    public const string Gone = "Ya no existe: la lista se actualizó.";
    public const string Changed = "La lista cambió mientras tanto y se actualizó. Revísala y vuelve a intentarlo.";

    /// <summary>Reads a failed result with a screen's texts.</summary>
    public static Refused Explain(ApiResult result, ChangeTexts texts)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(texts);

        if (result.Status is { } status && result.Field is { } field && texts.Fields.TryGetValue((status, field), out var message))
        {
            return new Refused(message, Reload: status == HttpStatusCode.Conflict, field); // a clash: the list behind it may be out of date
        }

        return result.Status switch
        {
            HttpStatusCode.Forbidden => new Refused(texts.Forbidden, Reload: false, Field: null),
            HttpStatusCode.NotFound => new Refused(Gone, Reload: true, Field: null),
            HttpStatusCode.Conflict => new Refused(texts.Conflict ?? Changed, Reload: true, Field: null),
            _ => new Refused($"{texts.Failure} Inténtalo de nuevo.", Reload: false, Field: null),
        };
    }
}

/// <summary>A screen's texts for its refused changes.</summary>
/// <param name="Failure">What failed, for anything else (e.g. "No se pudo guardar.").</param>
/// <param name="Forbidden">When the person may no longer do it (their role changed meanwhile).</param>
/// <param name="Fields">Texts for refusals about a field, by status and field (as on the wire).</param>
/// <param name="Conflict">A text for a conflict about no field, instead of the general "changed meanwhile".</param>
public sealed record ChangeTexts(
    string Failure, string Forbidden, IReadOnlyDictionary<(HttpStatusCode Status, string Field), string> Fields, string? Conflict = null);
