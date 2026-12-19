namespace BudgetManager.Ui.Shell;

/// <summary>
/// Which day a month screen shows after an add or edit dialog closes (Ingresos, Movimientos; D29): the day saved;
/// after a save that got no answer (cancelled since, or refused when sent again), the day of the first such save, since
/// the entry keeps the values of the first save that reached the server, and it may be there; else none (the month
/// asked for stays). One per dialog, so each form has its own.
/// </summary>
/// <param name="dayOf">The day a form's values are for.</param>
public sealed class DialogSaves<TValues>(Func<TValues, DateOnly> dayOf)
    where TValues : class
{
    private DateOnly? _unanswered;

    /// <summary>Sends as <paramref name="send"/> does, noting the first save that got no answer.</summary>
    public Func<TValues, Task<ApiResult>> Sending(Func<TValues, Task<ApiResult>> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        return async values =>
        {
            var result = await send(values);
            if (result.Unanswered)
            {
                _unanswered ??= dayOf(values); // it may have been saved all the same
            }

            return result;
        };
    }

    /// <summary>The day to show once the dialog closed, having saved <paramref name="saved"/> (null: nothing saved).</summary>
    public DateOnly? DayToShow(TValues? saved) => saved is not null ? dayOf(saved) : _unanswered;
}
