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
    /// Sends a change, unless one is being sent already (then null). Returns its result. A refusal about a field
    /// goes to <paramref name="atField"/> when given (a form shows it there), otherwise to a message like any other.
    /// When it works, <paramref name="done"/> runs before the reload, still one change at a time (e.g. showing a
    /// new pairing code at once, rather than after the list has reloaded).
    /// </summary>
    public async Task<TResult?> SendAsync<TResult>(
        Func<Task<TResult>> send, ChangeTexts texts, Action<Refusal>? atField = null, Func<TResult, Task>? done = null)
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
                if (done is not null)
                {
                    await done(result);
                }

                await reload();
                return result;
            }

            var refusal = Refusal.Explain(result, texts);
            if (refusal.Field is not null && atField is not null)
            {
                atField(refusal);
                if (refusal.Then == AfterRefusal.Reload)
                {
                    await reload(); // a clash: the list behind it may be out of date
                }
            }
            else
            {
                await ShowRefusalAsync(refusal);
            }

            return result;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>
    /// After a dialog that sends its own change closes (<see cref="SendingDialog"/>): says why it was refused, or else
    /// reloads (after any other close, even Cancelar, what was done shows).
    /// </summary>
    public Task AfterDialogAsync(DialogResult? result) => result is { Data: Refusal refusal } ? ShowRefusalAsync(refusal) : reload();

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
