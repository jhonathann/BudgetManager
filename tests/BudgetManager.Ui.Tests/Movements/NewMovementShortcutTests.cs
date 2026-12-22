using BudgetManager.Ui.Movements;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>The phone's "+" (#91): an ask raised for a Movimientos on view, and taken once.</summary>
public class NewMovementShortcutTests
{
    [Fact]
    public void An_ask_is_raised_and_taken_once()
    {
        var shortcut = new NewMovementShortcut();
        var raised = 0;
        shortcut.Asked += () => raised++;

        Assert.False(shortcut.Take()); // nothing asked yet
        shortcut.Ask();

        Assert.Equal(1, raised);
        Assert.True(shortcut.Take());
        Assert.False(shortcut.Take());
    }
}
