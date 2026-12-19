using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// What a dialog that sends its own change does (D29; TreeItemDialog, IncomeEntryDialog, BudgetDialog,
/// MovementDialog): it stays open while the change is sent, and shows a refusal where it belongs.
/// </summary>
public static class SendingDialog
{
    /// <summary>
    /// Sends with the dialog held open: a tap outside it or Escape would close it before the answer, and the page
    /// would reload before the change landed (an entry then seems missing, and is added twice).
    /// </summary>
    public static async Task<ApiResult> SendHeldOpenAsync(this IMudDialogInstance dialog, Func<Task<ApiResult>> send)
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
    /// Places a refused change, for a form with no field a refusal can name: above the buttons when it is worth trying
    /// again, with what was typed kept; otherwise the dialog closes with it, for the page to say why.
    /// </summary>
    public static Task PlaceRefusalAsync(this IMudDialogInstance dialog, Refusal refusal, Action<string> aboveButtons) =>
        PlaceRefusalAsync(dialog, refusal, aboveButtons, _ => false, () => Task.CompletedTask);

    /// <summary>
    /// Places a refused change (the page's own refusals go through <see cref="Changes.ShowRefusalAsync"/>): at one of
    /// the form's fields when it is about one (<paramref name="atField"/> says whether it showed it), reloading the
    /// page behind when the data changed meanwhile; above the buttons when it is worth trying again, with what was
    /// typed kept; otherwise the dialog closes with it, for the page to say why.
    /// </summary>
    public static async Task PlaceRefusalAsync(
        this IMudDialogInstance dialog, Refusal refusal, Action<string> aboveButtons, Func<Refusal, bool> atField, Func<Task> reload)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentNullException.ThrowIfNull(aboveButtons);
        ArgumentNullException.ThrowIfNull(atField);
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
