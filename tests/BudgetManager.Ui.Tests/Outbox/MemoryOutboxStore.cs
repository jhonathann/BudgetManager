using BudgetManager.Ui.Outbox;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>A device's outbox store, in memory: what was written, and a store that fails when asked to.</summary>
internal sealed class MemoryOutboxStore : IOutboxStore
{
    public string? Text { get; set; }

    public int Writes { get; private set; }

    public bool ReadFails { get; set; }

    public bool WriteFails { get; set; }

    public Task<string?> ReadAsync() => ReadFails ? throw new IOException("Unreadable") : Task.FromResult(Text);

    public Task WriteAsync(string queue)
    {
        if (WriteFails)
        {
            throw new IOException("Storage full");
        }

        (Text, Writes) = (queue, Writes + 1);
        return Task.CompletedTask;
    }
}
