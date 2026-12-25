using System.Diagnostics.CodeAnalysis;
using Android.Systems;

namespace BudgetManager.Mobile.Storage;

/// <summary>
/// Files the app writes to its private folder, on disk when the call returns (the device token, the outbox): written to
/// a ".next" file and flushed, renamed over the old one (one or the other, never half), and the folder flushed too, since
/// a rename is only on disk once the folder's own entry is. A failure throws (an <see cref="IOException"/>, or Android's
/// <see cref="ErrnoException"/>).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's file system: tried on the phone (docs/development.md).")]
internal static class DurableFile
{
    public static void Replace(string path, ReadOnlySpan<byte> content)
    {
        var next = path + ".next";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }

        File.Move(next, path, overwrite: true);
        FlushFolder(path);
    }

    public static void Delete(string path)
    {
        File.Delete(path);
        FlushFolder(path);
    }

    private static void FlushFolder(string path)
    {
        var folder = Os.Open(Path.GetDirectoryName(path)!, OsConstants.ORdonly, 0)!;
        try
        {
            Os.Fsync(folder);
        }
        finally
        {
            Os.Close(folder);
        }
    }
}
