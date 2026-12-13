using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Auth;

internal static class DeviceRevocation
{
    /// <summary>
    /// Revokes these devices now, for the given reason. A device already revoked keeps its original time and
    /// reason (the Devices view shows why it ended). Returns how many were revoked.
    /// </summary>
    internal static Task<int> RevokeAsync(this IQueryable<Device> devices, DateTimeOffset now, RevocationReason reason, CancellationToken cancellationToken) =>
        devices.Where(d => d.RevokedAt == null).ExecuteUpdateAsync(
            set => set.SetProperty(d => d.RevokedAt, now).SetProperty(d => d.RevokedReason, reason),
            cancellationToken);
}
