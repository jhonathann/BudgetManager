using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// How the screens open dialogs (#142), and the only place that calls MudBlazor's <c>ShowAsync</c> (a source check in
/// ShellTests holds it). MudBlazor closes the open dialogs on navigation, but until the address first changes after the
/// app starts it takes any change for leaving the page, so a screen writing its month in the address (<c>?mes=</c>) just
/// after a form opened (in the Android app's web view, a moment late) closed the form. So every dialog opts out of that
/// rule, and <see cref="AppDialogProvider"/> closes them when the page's path changes (D28).
/// </summary>
public static class AppDialogs
{
    /// <summary>Opens a dialog and waits for its answer (cancelled when the page is left).</summary>
    public static async Task<DialogResult?> AskAsync<TDialog>(this IDialogService dialogs, DialogParameters parameters)
        where TDialog : Microsoft.AspNetCore.Components.IComponent =>
        await (await dialogs.ShowAsync<TDialog>(null, parameters, Kept())).Result;

    /// <summary>Opens a dialog, a sheet, with its own options, without waiting for it.</summary>
    public static Task<IDialogReference> OpenAsync<TDialog>(this IDialogService dialogs, string title, DialogOptions options)
        where TDialog : Microsoft.AspNetCore.Components.IComponent =>
        dialogs.ShowAsync<TDialog>(title, Kept(options));

    /// <summary>Asks to confirm (<paramref name="yes"/> or «Cancelar»): whether it was confirmed.</summary>
    public static async Task<bool> ConfirmAsync(this IDialogService dialogs, string title, string text, string yes) =>
        await dialogs.ShowMessageBoxAsync(title, text, yesText: yes, cancelText: "Cancelar", options: Kept()) == true;

    // Kept open when only the address's query changes; closed on leaving the page (AppDialogProvider).
    private static DialogOptions Kept(DialogOptions? options = null) => (options ?? new DialogOptions()) with { CloseOnNavigation = false };
}
