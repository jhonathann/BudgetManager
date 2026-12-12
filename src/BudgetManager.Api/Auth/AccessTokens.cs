using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BudgetManager.Api.Auth;

/// <summary>Issues short-lived access tokens: JWTs signed with HMAC-SHA256 and the server's key (D15).</summary>
public sealed class AccessTokens(SymmetricSecurityKey key, TimeProvider time)
{
    public const string Issuer = "budgetmanager";
    public const string Audience = "budgetmanager-api";
    public const string MemberIdClaim = "sub";
    public const string DeviceIdClaim = "did";
    public const string RoleClaim = "role";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public (string Token, DateTimeOffset ExpiresAt) Issue(DeviceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var now = time.GetUtcNow();
        var expiresAt = now + Lifetime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                [MemberIdClaim] = session.MemberId.ToString(),
                [DeviceIdClaim] = session.DeviceId.ToString(),
                [RoleClaim] = EnumColumns.ToSnakeCase(session.Role.ToString()),
            },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
        return (token, expiresAt);
    }
}
