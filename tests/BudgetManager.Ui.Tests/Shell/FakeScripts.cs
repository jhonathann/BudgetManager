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

/// <summary>A browser whose every import waits for the test, each its own (<see cref="Loads"/>, in order).</summary>
internal sealed class QueuedScripts : IJSRuntime
{
    public List<TaskCompletionSource<IJSObjectReference>> Loads { get; } = [];

    // The import's own task, so a test can order what runs when it ends.
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        var load = new TaskCompletionSource<IJSObjectReference>();
        Loads.Add(load);
        return new ValueTask<TValue>((Task<TValue>)(object)load.Task);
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
