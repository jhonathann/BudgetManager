using Microsoft.AspNetCore.Components.Web;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// Ctrl+Enter, the app's key on a computer (D28): it opens «Nuevo movimiento» (#135, NewMovementKey) and saves the
/// movement form (#162). new-movement-key.js tells a press the same way in JavaScript: keep the two in step.
/// </summary>
public static class CtrlEnter
{
    /// <summary>The key, for a button's <c>aria-keyshortcuts</c>.</summary>
    public const string Keys = "Control+Enter";

    /// <summary>The key as a hint shows it.</summary>
    public const string Shown = "Ctrl+Enter";

    /// <summary>A press of it: with Ctrl and no other key held, not held down, not mid-composition.</summary>
    public static bool Pressed(KeyboardEventArgs key) =>
        key is { Key: "Enter", CtrlKey: true, AltKey: false, ShiftKey: false, MetaKey: false, Repeat: false, IsComposing: false };
}
