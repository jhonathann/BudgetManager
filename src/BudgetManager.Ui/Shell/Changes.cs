using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// A screen's changes (D29): one at a time (a second tap while one is sent is ignored, and the screen shows it is
/// busy), the data reloaded after one, and a refused one explained (<see cref="Refusal"/>), reloading when the data
/// changed meanwhile.
/// </summary>
/// <param name="snackbar">Where refusals are shown.</param>
/// <param name="reload">Loads the screen's data again.</param>
/// <param name="render">Redraws the screen (its StateHasChanged), so it shows it is busy at once.</param>
public sealed class Changes(ISnackbar snackbar, Func<Task> reload, Action render)
{
    /// <summary>Whether a change is being sent: the screen disables its buttons meanwhile.</summary>
    public bool Busy { get; private set; }

    /// <summary>
    /// Sends a change, unless one is being sent already (then null). Returns its result, so a caller can read what
    /// a change that worked answered (e.g. a new pairing code). A refusal about a field goes to
    /// <paramref name="atField"/> when given (a form shows it there), otherwise to a message like any other.
    /// </summary>
    public async Task<TResult?> SendAsync<TResult>(Func<Task<TResult>> send, ChangeTexts texts, Action<Refusal>? atField = null)
        where TResult : ApiResult
    {
        ArgumentNullException.ThrowIfNull(send);
        if (Busy)
        {
            return null;
        }

        Busy = true;
        render();
        try
        {
            var result = await send();
            if (result.Succeeded)
            {
                await reload();
            }
            else if (Refusal.Explain(result, texts) is { Field: not null } fieldRefusal && atField is not null)
            {
                atField(fieldRefusal);
                if (fieldRefusal.Then == AfterRefusal.Reload)
                {
                    await reload(); // a clash: the list behind it may be out of date
                }
            }
            else
            {
                await ShowRefusalAsync(Refusal.Explain(result, texts));
            }

            return result;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Tells the person why a change was refused, reloading when the data changed meanwhile.</summary>
    public async Task ShowRefusalAsync(Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        snackbar.Add(refusal.Message, Severity.Error);
        if (refusal.Then == AfterRefusal.Reload)
        {
            await reload();
        }
    }
}
