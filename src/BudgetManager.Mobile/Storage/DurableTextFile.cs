using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace BudgetManager.Mobile.Storage;

/// <summary>
/// One text the app keeps in a file of its private folder, which Android's backups and device transfers leave out (the
/// manifest), changed one step at a time and written durably (<see cref="DurableFile"/>): the outbox (D6) and what the
/// phone captured (D7). One process holds it, so one change at a time is enough. The whole change, reading, deciding
/// and writing, runs off the screen's thread; a failure is an <see cref="IOException"/>.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's file system: tried on the phone (docs/development.md); what each text means and its failures are tested in BudgetManager.Ui.Tests.")]
internal abstract class DurableTextFile(string name, string failure) : IDisposable
{
    private readonly SemaphoreSlim _change = new(1, 1);

    private string FilePath => Path.Combine(FileSystem.AppDataDirectory, name);

    public Task<string?> ChangeAsync(Func<string?, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return ChangeAsync((latest, _) => change(latest));
    }

    /// <summary>The same, given also when the text was last written (null: never).</summary>
    public async Task<string?> ChangeAsync(Func<string?, DateTimeOffset?, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _change.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var latest = File.Exists(FilePath) ? File.ReadAllText(FilePath, Encoding.UTF8) : null;
                DateTimeOffset? written = latest is null ? null : new DateTimeOffset(File.GetLastWriteTimeUtc(FilePath), TimeSpan.Zero);
                if (change(latest, written) is not { } next)
                {
                    return latest;
                }

                DurableFile.Replace(FilePath, Encoding.UTF8.GetBytes(next));
                return next;
            });
        }
        catch (Exception e) when (e is UnauthorizedAccessException or Java.Lang.Exception)
        {
            throw new IOException(failure, e);
        }
        finally
        {
            _change.Release();
        }
    }

    public void Dispose()
    {
        _change.Dispose();
        GC.SuppressFinalize(this);
    }
}
