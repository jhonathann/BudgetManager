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

/// <summary>Runs <paramref name="delete"/> when a save fails, as if another phone deleted the row just then.</summary>
internal sealed class DeleteOnClash(Func<Task> delete) : SaveChangesInterceptor
{
    public override async Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default) =>
        await delete();
}
