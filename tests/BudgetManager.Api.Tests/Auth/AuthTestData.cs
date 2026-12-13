using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;

namespace BudgetManager.Api.Tests.Auth;

internal static class AuthTestData
{
    /// <summary>A new member and a fresh pairing code for them.</summary>
    internal static async Task<(Guid MemberId, string Code)> IssueCodeAsync(PostgresFixture postgres, CancellationToken cancellationToken)
    {
        await using var db = postgres.CreateContext();
        var member = new Member { DisplayName = $"Endpoint member {Guid.NewGuid():N}" };
        db.Members.Add(member);
        await db.SaveChangesAsync(cancellationToken);
        var issued = await new PairingService(db, TestSettings.Hasher, TimeProvider.System).IssueAsync(member.Id, null, cancellationToken);
        return (member.Id, issued.Code);
    }
}
