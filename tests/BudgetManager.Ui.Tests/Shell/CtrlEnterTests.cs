using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components.Web;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>Ctrl+Enter (D28: #135, #162): a press with Ctrl and no other key held, not held down, not mid-composition.</summary>
public class CtrlEnterTests
{
    [Theory]
    [InlineData("Enter", true, false, false, false, false, false, true)]
    [InlineData("Enter", false, false, false, false, false, false, false)] // Enter alone
    [InlineData("Enter", true, true, false, false, false, false, false)]   // with Alt (AltGr on a Spanish keyboard is Ctrl+Alt)
    [InlineData("Enter", true, false, true, false, false, false, false)]   // with Shift
    [InlineData("Enter", true, false, false, true, false, false, false)]   // with the Windows or Command key
    [InlineData("Enter", true, false, false, false, true, false, false)]   // held down
    [InlineData("Enter", true, false, false, false, false, true, false)]   // an input method composing
    [InlineData("a", true, false, false, false, false, false, false)]
    public void A_press_is_ctrl_and_enter_only(string key, bool ctrl, bool alt, bool shift, bool meta, bool repeat, bool composing, bool pressed) =>
        Assert.Equal(pressed, CtrlEnter.Pressed(new KeyboardEventArgs { Key = key, CtrlKey = ctrl, AltKey = alt, ShiftKey = shift, MetaKey = meta, Repeat = repeat, IsComposing = composing }));

    [Fact]
    public void The_hints_say_it()
    {
        Assert.Equal(("Control+Enter", "Ctrl+Enter"), (CtrlEnter.Keys, CtrlEnter.Shown));
        Assert.False(CtrlEnter.Pressed(null!));
    }
}
