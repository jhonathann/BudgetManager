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
    /// a change that worked answered (e.g. a new pairing code).
    /// </summary>
    public async Task<TResult?> SendAsync<TResult>(Func<Task<TResult>> send, ChangeTexts texts)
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
