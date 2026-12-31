using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>The Android app's own parts (#212): what they were told to show, in order.</summary>
internal sealed class FakeDeviceTheme : IDeviceTheme
{
    public List<ThemeChoice> Shown { get; } = [];

    public void Show(ThemeChoice choice) => Shown.Add(choice);
}
