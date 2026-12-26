using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// How the app's dialogs close when the page changes (#142). MudBlazor closes the open dialogs on navigation, but until
/// the address first changes after the app starts it takes any change for leaving the page, so a screen writing its
/// month in the address (<c>?mes=</c>) just after a form opened (in the Android app's web view, a moment late) closed
/// the form. So every dialog opts out (<see cref="Options"/>), and <see cref="LeavingClosesDialogs"/> closes them when
/// the page's path changes, as leaving a screen did before. Recheck after a MudBlazor update.
/// </summary>
public static class DialogsOnLeaving
{
    /// <summary>A dialog's options, kept open when only the address's query changes (closed on leaving the page).</summary>
    public static DialogOptions Options(DialogOptions? options = null) => (options ?? new DialogOptions()) with { CloseOnNavigation = false };
}
