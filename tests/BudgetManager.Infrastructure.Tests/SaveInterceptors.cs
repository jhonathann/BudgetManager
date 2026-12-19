using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BudgetManager.Infrastructure.Tests;

/// <summary>Makes every save fail for a reason that isn't a reused id.</summary>
internal sealed class FailSaves : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        throw new DbUpdateException("Simulated failure.", new InvalidOperationException("Not a reused id."));
}

/// <summary>
/// Another phone saving the same row at the same moment: <paramref name="otherSave"/> runs just before this save (so
/// this one clashes on the id), and <paramref name="afterClash"/>, if given, just after it fails (e.g. a delete).
/// </summary>
internal sealed class RaceOnSave(Func<Task> otherSave, Func<Task>? afterClash = null) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await otherSave();
        return result;
    }

    public override async Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (afterClash is not null)
        {
            await afterClash();
        }
    }
}
