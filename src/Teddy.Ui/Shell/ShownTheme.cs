using Microsoft.JSInterop;

namespace Teddy.Ui.Shell;

/// <summary>
/// The look chosen on this device (#212): kept by theme.js, which applies it to budget.css's colours before the app
/// starts; <c>Routes</c> gives MudBlazor's the same. It is the device's, whoever is signed in, so signing out keeps it.
/// </summary>
public sealed class ShownTheme(IJSRuntime js)
{
    private const string Light = "light"; // theme.js's names
    private const string Dark = "dark";

    /// <summary>The choice was read or changed.</summary>
    public event Action? Changed;

    public ThemeChoice Choice { get; private set; }

    /// <summary>Reads what the page started with.</summary>
    public async Task LoadAsync() => Set(await js.InvokeAsync<string?>("teddyTheme.chosen") switch
    {
        Light => ThemeChoice.Light,
        Dark => ThemeChoice.Dark,
        _ => ThemeChoice.Automatic,
    });

    /// <summary>Shows the app this way from now on, on this device.</summary>
    public async Task ChooseAsync(ThemeChoice choice)
    {
        await js.InvokeVoidAsync("teddyTheme.choose", choice switch
        {
            ThemeChoice.Light => Light,
            ThemeChoice.Dark => Dark,
            _ => null,
        });
        Set(choice);
    }

    private void Set(ThemeChoice choice)
    {
        Choice = choice;
        Changed?.Invoke();
    }
}
