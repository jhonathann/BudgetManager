using System.Diagnostics.CodeAnalysis;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Mobile.Storage;

/// <summary>
/// The Android app's device memory (D6, #110): MAUI's preferences (Android's SharedPreferences, in the app's private
/// folder, which backups and device transfers leave out: the manifest). They save in the background, which is enough:
/// remembering is a shortcut, never needed. A failure is nothing remembered, as <see cref="IDeviceMemory"/> promises.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's preferences: tried on the phone (docs/development.md); what is remembered, and when, is DeviceSession's, tested in BudgetManager.Ui.Tests.")]
internal sealed class PreferencesMemory : IDeviceMemory
{
    private const string Prefix = "memory-";

    public Task<string?> RecallAsync(string name)
    {
        try
        {
            return Task.FromResult(Preferences.Default.Get<string?>(Prefix + name, null));
        }
        catch (Exception e) when (e is Java.Lang.Exception or InvalidCastException)
        {
            return Task.FromResult<string?>(null);
        }
    }

    public Task RememberAsync(string name, string? text)
    {
        try
        {
            if (text is null)
            {
                Preferences.Default.Remove(Prefix + name);
            }
            else
            {
                Preferences.Default.Set(Prefix + name, text);
            }
        }
        catch (Java.Lang.Exception)
        {
            // Lost: the next sign-in remembers it again.
        }

        return Task.CompletedTask;
    }
}
