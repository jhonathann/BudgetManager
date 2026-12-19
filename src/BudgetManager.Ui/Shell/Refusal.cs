using System.Net;

namespace BudgetManager.Ui.Shell;

/// <summary>What happens after a refused change (D29).</summary>
public enum AfterRefusal
{
    /// <summary>Worth trying again as it is (no answer, a server error, a value to correct): keep what was typed.</summary>
    TryAgain,

    /// <summary>The data changed meanwhile (gone, or a clash): the screen reloads, since trying again as it was can't work.</summary>
    Reload,

    /// <summary>The person may no longer do it (their role changed): nothing to retry or reload.</summary>
    Stop,
}

/// <summary>
/// What to tell the person when a change was refused, and what happens next (D29). When it is about a field they
/// typed, <see cref="Field"/> names it, so a form shows the message there.
/// </summary>
/// <param name="Message">The Spanish text to show.</param>
/// <param name="Then">What happens next.</param>
/// <param name="Field">The request field it is about (as on the wire), when it is about one.</param>
public sealed record Refusal(string Message, AfterRefusal Then, string? Field)
{
    public const string Gone = "Ya no existe: la lista se actualizó.";
    public const string Changed = "La lista cambió mientras tanto y se actualizó. Revísala y vuelve a intentarlo.";

    /// <summary>Reads a failed result with a screen's texts.</summary>
    public static Refusal Explain(ApiResult result, ChangeTexts texts)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(texts);

        if (result.Status is { } status && result.Field is { } field && texts.Fields.TryGetValue((status, field), out var message))
        {
            // A clash (409) means the data behind it may be out of date; a value to correct (400) doesn't.
            return new Refusal(message, status == HttpStatusCode.Conflict ? AfterRefusal.Reload : AfterRefusal.TryAgain, field);
        }

        return result.Status switch
        {
            HttpStatusCode.Forbidden => new Refusal(texts.Forbidden, AfterRefusal.Stop, Field: null),
            HttpStatusCode.NotFound => new Refusal(Gone, AfterRefusal.Reload, Field: null),
            HttpStatusCode.Conflict => new Refusal(texts.Conflict ?? Changed, AfterRefusal.Reload, Field: null),
            _ => new Refusal($"{texts.Failure} Inténtalo de nuevo.", AfterRefusal.TryAgain, Field: null),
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
