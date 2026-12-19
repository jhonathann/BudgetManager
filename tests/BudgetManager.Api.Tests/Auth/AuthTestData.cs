using System.Net.Http.Headers;
using BudgetManager.Api.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;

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

    /// <summary>
    /// A member with a paired device and an HTTP client signed in as that device, in the shared test database or in
    /// the one at <paramref name="connectionString"/> (the API's, when a test gives it its own).
    /// </summary>
    internal static async Task<SignedIn> SignedInAsync(
        PostgresFixture postgres, WebApplicationFactory<Program> factory, MemberRole role, CancellationToken cancellationToken, string? connectionString = null)
    {
        await using var db = connectionString is null ? postgres.CreateContext() : new BudgetDbContext(BudgetDatabase.CreateOptions(connectionString));
        var member = new Member { DisplayName = $"Endpoint {role} {Guid.NewGuid():N}", Role = role };
        db.Members.Add(member);
        await db.SaveChangesAsync(cancellationToken);
        var pairing = new PairingService(db, TestSettings.Hasher, TimeProvider.System);
        var paired = await pairing.RedeemAsync((await pairing.IssueAsync(member.Id, null, cancellationToken)).Code, "Phone", DevicePlatform.Android, cancellationToken);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(paired!.DeviceId, member.Id, role));
        return new SignedIn(member.Id, member.DisplayName, paired.DeviceId, client);
    }

    /// <summary>An access token as signing in would issue it (the device token isn't part of it).</summary>
    internal static string Token(Guid deviceId, Guid memberId, MemberRole role) =>
        new AccessTokens(new SymmetricSecurityKey(Convert.FromBase64String(TestSettings.AccessTokenKey)), TimeProvider.System)
            .Issue(new DeviceSession(deviceId, memberId, role, DeviceToken: "")).Token;

    internal sealed record SignedIn(Guid MemberId, string Name, Guid DeviceId, HttpClient Client) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }
}
