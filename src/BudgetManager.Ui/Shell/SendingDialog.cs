using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// What a dialog that sends its own change does (D29; TreeItemDialog, IncomeEntryDialog): it stays open while the
/// change is sent, and shows a refusal where it belongs.
/// </summary>
public static class SendingDialog
{
    /// <summary>
    /// Sends with the dialog held open: a tap outside it or Escape would close it before the answer, and the page
    /// would reload before the change landed (an entry then seems missing, and is added twice).
    /// </summary>
    public static async Task<T> SendHeldOpenAsync<T>(this IMudDialogInstance dialog, Func<Task<T>> send)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(send);
        var options = dialog.Options;
        await dialog.SetOptionsAsync(options with { BackdropClick = false, CloseOnEscapeKey = false });
        try
        {
            return await send();
        }
        finally
        {
            await dialog.SetOptionsAsync(options);
        }
    }

    /// <summary>
    /// Shows a refused change: at one of the form's fields when it is about one (<paramref name="atField"/> says
    /// whether it showed it), reloading the page behind when the data changed meanwhile; above the buttons when it is
    /// worth trying again, with what was typed kept; otherwise the dialog closes with it, for the page to say why.
    /// </summary>
    public static async Task ShowRefusalAsync(
        this IMudDialogInstance dialog, Refusal refusal, Func<Refusal, bool> atField, Action<string> aboveButtons, Func<Task> reload)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentNullException.ThrowIfNull(atField);
        ArgumentNullException.ThrowIfNull(aboveButtons);
        ArgumentNullException.ThrowIfNull(reload);
        if (atField(refusal))
        {
            if (refusal.Then == AfterRefusal.Reload)
            {
                await reload(); // a clash at a field: the list behind may be out of date
            }
        }
        else if (refusal.Then == AfterRefusal.TryAgain)
        {
            aboveButtons(refusal.Message);
        }
        else
        {
            dialog.Close(DialogResult.Ok(refusal)); // the data changed, or this can't be done any more
        }
    }
}
