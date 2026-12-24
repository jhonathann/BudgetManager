using BudgetManager.Ui.Auth;

namespace BudgetManager.Ui.Tests;

/// <summary>The device's store, in memory; each step can fail as a phone's storage might, and saving can wait.</summary>
internal sealed class MemoryTokenStore : IDeviceTokenStore
{
    public string? Token { get; set; }

    public bool GetFails { get; set; }

    public bool SetFails { get; set; }

    public bool RemoveFails { get; set; }

    public TaskCompletionSource? HeldSet { get; set; }

    public Task<string?> GetAsync() => GetFails ? throw new InvalidOperationException("keystore") : Task.FromResult(Token);

    public async Task SetAsync(string deviceToken)
    {
        if (HeldSet is { } held)
        {
            await held.Task;
        }

        Token = SetFails ? throw new InvalidOperationException("keystore") : deviceToken;
    }

    public Task RemoveAsync()
    {
        Token = RemoveFails ? throw new InvalidOperationException("keystore") : null;
        return Task.CompletedTask;
    }
}
