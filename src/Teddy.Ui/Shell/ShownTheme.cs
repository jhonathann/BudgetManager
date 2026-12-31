using Microsoft.JSInterop;

namespace Teddy.Ui.Shell;

/// <summary>
/// The look chosen on this device (#212): kept by theme.js, which applies it to budget.css's colours before the app
/// starts; <c>Routes</c> gives MudBlazor's the same, and <see cref="IDeviceTheme"/> the device's own
/// parts. It is the device's, whoever is signed in, so signing out keeps it.
/// </summary>
public sealed class ShownTheme(IJSRuntime js, IDeviceTheme device)
{
    private const string Light = "light"; // theme.js's names
    private const string Dark = "dark";

    /// <summary>The choice was read or changed.</summary>
    public event Action? Changed;

    public ThemeChoice Choice { get; private set; }

    /// <summary>Reads what the page started with. Without the script (it didn't load) nothing was chosen: as the device is set.</summary>
    public async Task LoadAsync()
    {
        string? chosen;
        try
        {
            chosen = await js.InvokeAsync<string?>("teddyTheme.chosen");
        }
        catch (JSException)
        {
            chosen = null;
        }

        Choice = chosen switch
        {
            Light => ThemeChoice.Light,
            Dark => ThemeChoice.Dark,
            _ => ThemeChoice.Automatic,
        };
        Show();
    }

    /// <summary>Shows the app this way from now on, on this device. Without the script nothing changes.</summary>
    public async Task ChooseAsync(ThemeChoice choice)
    {
        var before = Choice;
        Choice = choice; // before the script answers: the picker is drawn meanwhile, and shows what was just picked
        try
        {
            await js.InvokeVoidAsync("teddyTheme.choose", choice switch
            {
                ThemeChoice.Light => Light,
                ThemeChoice.Dark => Dark,
                _ => null,
            });
        }
        catch (JSException)
        {
            Choice = before; // what is still shown: MudBlazor's colours alone would leave the page half in each theme
        }

        Show();
    }

    // The device first: in the Android app the page reads the device's setting through it (Routes asks it on Changed).
    private void Show()
    {
        device.Show(Choice);
        Changed?.Invoke();
    }
}
