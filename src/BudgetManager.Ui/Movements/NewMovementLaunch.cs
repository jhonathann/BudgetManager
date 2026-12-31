using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Movements;

/// <summary>
/// «Nuevo movimiento» asked from outside the screens (#126: the Android app's home-screen widget and its icon's
/// shortcut), kept until the signed-in screens take it (NewMovementFromOutside, which says what then happens). Asked
/// twice before it is taken, it is still one form.
/// </summary>
public sealed class NewMovementLaunch : OutsideRequest
{
    public void Ask() => Put(""); // nothing to carry

    /// <summary>Whether it was asked since it was last taken; taken either way.</summary>
    public bool Take() => TakePending() is not null;
}
