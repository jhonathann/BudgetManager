using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>A browser where scripts can't be fetched: every import fails, counted.</summary>
internal sealed class NoScripts : IJSRuntime
{
    public int Imports { get; private set; }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        Imports++;
        return ValueTask.FromException<TValue>(new JSException("Failed to fetch dynamically imported module"));
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);
}

/// <summary>A browser whose script loads (or fails to) when the test says.</summary>
internal sealed class SlowScripts : IJSRuntime
{
    public TaskCompletionSource<IJSObjectReference> Loading { get; } = new();

    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => (TValue)await Loading.Task;

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);
}
