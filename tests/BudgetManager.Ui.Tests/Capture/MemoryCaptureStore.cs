using BudgetManager.Ui.Capture;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// What the phone keeps, in memory, for the tests: its text and when it was written, how many writes, a failing write
/// or read, a held change.
/// </summary>
public sealed class MemoryCaptureStore(TimeProvider? clock = null) : ICaptureStore
{
    public string? Text { get; set; }

    public DateTimeOffset? WrittenAt { get; set; }

    public int Writes { get; private set; }

    public bool WriteFails { get; set; }

    public bool ReadFails { get; set; }

    public TaskCompletionSource? Hold { get; set; }

    public async Task<string?> ChangeAsync(Func<string?, DateTimeOffset?, string?> change)
    {
        if (Hold is { } hold)
        {
            await hold.Task;
        }

        if (ReadFails)
        {
            throw new IOException("The phone's storage failed.");
        }

        if (change(Text, Text is null ? null : WrittenAt) is { } next)
        {
            if (WriteFails)
            {
                throw new IOException("The phone's storage failed.");
            }

            Text = next;
            WrittenAt = (clock ?? TimeProvider.System).GetUtcNow();
            Writes++;
        }

        return Text;
    }
}
