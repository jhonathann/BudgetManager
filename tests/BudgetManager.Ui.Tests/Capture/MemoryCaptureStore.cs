using BudgetManager.Ui.Capture;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>What the phone keeps, in memory, for the tests: its text, how many writes, a failing write, a held change.</summary>
public sealed class MemoryCaptureStore : ICaptureStore
{
    public string? Text { get; set; }

    public int Writes { get; private set; }

    public bool WriteFails { get; set; }

    public TaskCompletionSource? Hold { get; set; }

    public async Task<string?> ChangeAsync(Func<string?, string?> change)
    {
        if (Hold is { } hold)
        {
            await hold.Task;
        }

        if (change(Text) is { } next)
        {
            if (WriteFails)
            {
                throw new IOException("The phone's storage failed.");
            }

            Text = next;
            Writes++;
        }

        return Text;
    }
}
