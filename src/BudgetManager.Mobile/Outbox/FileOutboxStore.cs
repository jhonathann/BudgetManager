using System.Diagnostics.CodeAnalysis;
using System.Text;
using BudgetManager.Mobile.Storage;
using BudgetManager.Ui.Outbox;

namespace BudgetManager.Mobile.Outbox;

/// <summary>
/// The Android app's outbox store (D6, #110): one file in the app's private folder, which Android's backups and device
/// transfers leave out (the manifest), written durably (<see cref="DurableFile"/>). One process holds it, so one change
/// at a time is enough (and <see cref="MovementOutbox"/> already sends one at a time). The file and disk work runs off
/// the screen's thread; a failure is an <see cref="IOException"/>, as the store promises.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's file system: tried on the phone (docs/development.md); what the queue means and its failures are MovementOutbox's, tested in BudgetManager.Ui.Tests.")]
internal sealed class FileOutboxStore : IOutboxStore, IDisposable
{
    private readonly SemaphoreSlim _change = new(1, 1);

    private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "outbox");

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

            await OnDisk(() => DurableFile.Replace(FilePath, Encoding.UTF8.GetBytes(next)));
            return next;
        }
        finally
        {
            _change.Release();
        }
    }

    public async Task<bool> TrySendTurnAsync(Func<Task> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        await send();
        return true;
    }

    public void Dispose() => _change.Dispose();

    // Off the screen's thread, with Android's own failures as the store's.
    private static async Task<T> OnDisk<T>(Func<T> work)
    {
        try
        {
            return await Task.Run(work);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or Java.Lang.Exception)
        {
            throw new IOException("The outbox's file couldn't be kept.", e);
        }
    }

    private static async Task OnDisk(Action work) => await OnDisk(() =>
    {
        work();
        return true;
    });
}
