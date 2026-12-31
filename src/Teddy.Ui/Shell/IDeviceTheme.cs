namespace Teddy.Ui.Shell;

/// <summary>
/// The parts of the app the device draws itself (#212): the Android app's splash screen and the bars around the page,
/// which go with the look chosen for the screens (<see cref="ShownTheme"/>). A browser has none (<c>theme.js</c> sees to
/// its bar).
/// </summary>
public interface IDeviceTheme
{
    /// <summary>Shows them this way from now on, the next start included.</summary>
    void Show(ThemeChoice choice);
}

/// <summary>The web app's: nothing of its own to show.</summary>
public sealed class NoDeviceTheme : IDeviceTheme
{
    public void Show(ThemeChoice choice)
    {
        // The page is all there is.
    }
}
