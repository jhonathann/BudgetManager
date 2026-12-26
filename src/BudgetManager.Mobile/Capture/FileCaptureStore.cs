using System.Diagnostics.CodeAnalysis;
using System.Text;
using BudgetManager.Mobile.Storage;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Mobile.Capture;

/// <summary>
/// Where the phone keeps the notifications it captured (D7, #111): one file in the app's private folder, which no other
/// app can read and Android's backups and device transfers leave out (the manifest), written durably
/// (<see cref="DurableFile"/>), one change at a time, off the screen's thread.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's file system: tried on the phone (docs/development.md); what is kept and for how long is CapturedNotifications', tested in BudgetManager.Ui.Tests.")]
internal sealed class FileCaptureStore : ICaptureStore, IDisposable
{
    private readonly SemaphoreSlim _change = new(1, 1);

    private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "captured");

    public async Task<string?> ChangeAsync(Func<string?, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _change.WaitAsync();
        try
        {
            var latest = await OnDisk(() => File.Exists(FilePath) ? File.ReadAllText(FilePath, Encoding.UTF8) : null);
            if (change(latest) is not { } next)
            {
                return latest;
            }

            await OnDisk(() =>
            {
                DurableFile.Replace(FilePath, Encoding.UTF8.GetBytes(next));
                return true;
            });
            return next;
        }
        finally
        {
            _change.Release();
        }
    }

    public void Dispose() => _change.Dispose();

    private static async Task<T> OnDisk<T>(Func<T> work)
    {
        try
        {
            return await Task.Run(work);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or Java.Lang.Exception)
        {
            throw new IOException("The captured notifications' file couldn't be kept.", e);
        }
    }
}
