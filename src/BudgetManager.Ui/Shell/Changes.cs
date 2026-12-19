using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// A screen's changes (D29): one at a time (a second tap while one is sent is ignored, and the screen shows it is
/// busy), the data reloaded after one, and a refused one explained (<see cref="Refused"/>), reloading when the data
/// changed meanwhile.
/// </summary>
/// <param name="snackbar">Where refusals are shown.</param>
/// <param name="reload">Loads the screen's data again.</param>
/// <param name="render">Redraws the screen (its StateHasChanged), so it shows it is busy at once.</param>
public sealed class Changes(ISnackbar snackbar, Func<Task> reload, Action render)
{
    /// <summary>Whether a change is being sent: the screen disables its buttons meanwhile.</summary>
    public bool Busy { get; private set; }

    /// <summary>Sends a change, unless one is being sent already.</summary>
    public async Task SendAsync(Func<Task<ApiResult>> send, ChangeTexts texts)
    {
        ArgumentNullException.ThrowIfNull(send);
        if (Busy)
        {
            return;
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
                await ShowAsync(Refused.Explain(result, texts));
            }
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Tells the person why a change was refused, reloading when the data changed meanwhile.</summary>
    public async Task ShowAsync(Refused refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        snackbar.Add(refused.Message, Severity.Error);
        if (refused.Reload)
        {
            await reload();
        }
    }
}
