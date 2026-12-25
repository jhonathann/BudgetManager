using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>What a device remembers, in memory: texts by name; and, when told, a read that waits for the test.</summary>
internal sealed class FakeDeviceMemory : IDeviceMemory
{
    public Dictionary<string, string> Texts { get; } = [];

    /// <summary>When set, a read waits for it (to change things meanwhile).</summary>
    public TaskCompletionSource? HoldReads { get; set; }

    public async Task<string?> RecallAsync(string name)
    {
        if (HoldReads is { } held)
        {
            await held.Task;
        }

        return Texts.GetValueOrDefault(name);
    }

    public Task RememberAsync(string name, string? text)
    {
        if (text is null)
        {
            Texts.Remove(name);
        }
        else
        {
            Texts[name] = text;
        }

        return Task.CompletedTask;
    }

    public Task ForgetAllAsync()
    {
        Texts.Clear();
        return Task.CompletedTask;
    }
}
