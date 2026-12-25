using System.Diagnostics.CodeAnalysis;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Mobile.Storage;

/// <summary>
/// The Android app's device memory (D6, #110): MAUI's preferences (Android's SharedPreferences, a file of their own in
/// the app's private folder, which backups and device transfers leave out: the manifest). They save in the background,
/// which is enough: remembering is a shortcut, never needed. A failure is nothing remembered, as
/// <see cref="IDeviceMemory"/> promises.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's preferences: tried on the phone (docs/development.md); what is remembered, and when, is DeviceSession's, tested in BudgetManager.Ui.Tests.")]
[SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remembering is a shortcut: whatever Android throws, it must not stop a sign-in or a sign-out (IDeviceMemory never throws).")]
internal sealed class PreferencesMemory : IDeviceMemory
{
    private const string File = "device-memory"; // its own preferences file: forgetting all of it forgets nothing else

    public Task<string?> RecallAsync(string name)
    {
        try
        {
            return Task.FromResult(Preferences.Default.Get<string?>(name, null, File));
        }
        catch (Exception)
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
                Preferences.Default.Remove(name, File);
            }
            else
            {
                Preferences.Default.Set(name, text, File);
            }
        }
        catch (Exception)
        {
            // Lost: the next sign-in remembers it again.
        }

        return Task.CompletedTask;
    }

    public Task ForgetAllAsync()
    {
        try
        {
            Preferences.Default.Clear(File);
        }
        catch (Exception)
        {
            // Lost: the next sign-in that reaches the server signs it out again, or remembers who it is.
        }

        return Task.CompletedTask;
    }
}
