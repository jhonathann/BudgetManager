using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// A screen's data and how it loads (D29): only the newest load's answer is used, so a late, older one can't undo a
/// newer screen (even when the newer one then fails: an older answer may be for something no longer asked for); the
/// first load that fails shows "Reintentar", and a retry shows the loading placeholders again; a reload that fails keeps what was
/// shown and says so.
/// </summary>
/// <typeparam name="T">What the screen shows (its API response).</typeparam>
/// <param name="snackbar">Where a failed reload is mentioned.</param>
public sealed class Loads<T>(ISnackbar snackbar)
    where T : class
{
    private int _count;

    /// <summary>What the screen shows: the newest answer that came, or null before the first one.</summary>
    public T? Value { get; private set; }

    /// <summary>Whether the first load failed (nothing to show: the screen offers to retry).</summary>
    public bool Failed { get; private set; }

    /// <summary>Loads. False when this load, the newest, failed (a load overtaken by a newer one leaves it to that one).</summary>
    public async Task<bool> LoadAsync(Func<Task<ApiResult<T>>> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        var mine = ++_count;
        Failed = false; // nothing shown yet: "Reintentar" gives way to the loading placeholders while it loads
        var result = await load();
        if (mine != _count)
        {
            return true;
        }

        if (result.Value is { } loaded)
        {
            (Value, Failed) = (loaded, false);
            return true;
        }

        if (Value is null)
        {
            Failed = true;
        }
        else
        {
            snackbar.Add("No se pudo actualizar la lista. Se muestra la última que se cargó.", Severity.Warning);
        }

        return false;
    }
}
