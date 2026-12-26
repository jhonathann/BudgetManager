using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// Whether the screen holds something a request from outside the screens (#126: «Nuevo movimiento» from the Android
/// widget or icon shortcut) must not take it away from: an open dialog (a second form over a first could save a
/// movement twice, and leaving a screen closes its dialogs) or the budget editor (shares typed, a save under way). One
/// for the app, as the dialogs are (they live above the screens, Routes), so a dialog still open when the screens are
/// rebuilt (a role change, AuthGate) still counts. It also closes them when the page is left (LeavingClosesDialogs).
/// </summary>
public sealed class BusyScreen : IDisposable
{
    private readonly IDialogService _dialogs;
    private readonly List<IDialogReference> _open = [];
    private int _held;

    public BusyScreen(IDialogService dialogs)
    {
        _dialogs = dialogs;
        dialogs.DialogInstanceAddedAsync += OnDialogOpened;
    }

    /// <summary>Whether a dialog is open or something is held (<see cref="Hold"/>).</summary>
    public bool IsBusy
    {
        get
        {
            ForgetClosed();
            return _open.Count > 0 || _held > 0;
        }
    }

    /// <summary>Held while it shows (the budget editor); <see cref="Release"/> once it is gone.</summary>
    public void Hold() => _held++;

    public void Release() => _held--;

    /// <summary>Closes the dialogs still open (the page was left: <see cref="LeavingClosesDialogs"/>).</summary>
    public void CloseDialogs()
    {
        ForgetClosed();
        foreach (var dialog in _open.ToList())
        {
            dialog.Close();
        }
    }

    public void Dispose() => _dialogs.DialogInstanceAddedAsync -= OnDialogOpened;

    private Task OnDialogOpened(IDialogReference dialog)
    {
        ForgetClosed();
        _open.Add(dialog);
        return Task.CompletedTask;
    }

    // A dialog's Result ends when it closes, however it closes (its buttons, the screen left).
    private void ForgetClosed() => _open.RemoveAll(dialog => dialog.Result.IsCompleted);
}
