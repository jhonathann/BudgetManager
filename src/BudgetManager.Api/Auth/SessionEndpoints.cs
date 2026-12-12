using System.Security.Claims;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Api.Auth;

/// <summary>What a paired device sends to sign in.</summary>
public sealed record TokenRequest(string? DeviceToken);

/// <summary>
/// A short-lived access token, and the device's next device token: the one sent is no longer valid, so the
/// device must store this one before anything else.
/// </summary>
public sealed record TokenResponse(string AccessToken, DateTimeOffset ExpiresAt, string DeviceToken);

/// <summary>Who is signed in, on which device.</summary>
public sealed record MeResponse(Guid MemberId, string DisplayName, string Role, Guid DeviceId);

public static class SessionEndpoints
{
    public const string RateLimitPolicy = "token";
    public const string InvalidTokenMessage = "The device token is invalid or the device is no longer paired.";

    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonymous by design: the device token in the body is the credential.
        app.MapPost("/auth/token", TokenAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);

        // The first endpoint that needs a signed-in device (all do, unless they say otherwise).
        app.MapGet("/me", MeAsync);
        return app;
    }

    private static async Task<IResult> TokenAsync(
        TokenRequest request, DeviceSessions sessions, AccessTokens accessTokens, HttpContext http, CancellationToken cancellationToken)
    {
        var session = await sessions.RotateAsync(request.DeviceToken, cancellationToken);
        if (session is null)
        {
            return Results.Problem(title: InvalidTokenMessage, statusCode: StatusCodes.Status401Unauthorized);
        }

        var (accessToken, expiresAt) = accessTokens.Issue(session);
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new TokenResponse(accessToken, expiresAt, session.DeviceToken));
    }

    private static async Task<IResult> MeAsync(ClaimsPrincipal user, BudgetDbContext db, CancellationToken cancellationToken)
    {
        // The token was validated, and its device and member checked, before this runs.
        var memberId = Guid.Parse(user.FindFirst(AccessTokens.MemberIdClaim)!.Value);
        var deviceId = Guid.Parse(user.FindFirst(AccessTokens.DeviceIdClaim)!.Value);
        var member = await db.Members.AsNoTracking().SingleAsync(m => m.Id == memberId, cancellationToken);
        return Results.Ok(new MeResponse(member.Id, member.DisplayName, EnumColumns.ToSnakeCase(member.Role.ToString()), deviceId));
    }
}
