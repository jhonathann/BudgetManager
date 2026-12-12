using System.Security.Claims;
using BudgetManager.Contracts.Auth;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Auth;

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

    private static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> TokenAsync(
        TokenRequest request, DeviceSessions sessions, AccessTokens accessTokens, HttpContext http, CancellationToken cancellationToken)
    {
        var session = await sessions.RotateAsync(request.DeviceToken, cancellationToken);
        if (session is null)
        {
            return TypedResults.Problem(title: InvalidTokenMessage, statusCode: StatusCodes.Status401Unauthorized);
        }

        var (accessToken, expiresAt) = accessTokens.Issue(session);
        http.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(new TokenResponse(accessToken, expiresAt, session.DeviceToken));
    }

    private static async Task<Ok<MeResponse>> MeAsync(ClaimsPrincipal user, MemberAdministration members, CancellationToken cancellationToken)
    {
        // The token was validated, and its device and member checked, before this runs.
        var memberId = Guid.Parse(user.FindFirst(AccessTokens.MemberIdClaim)!.Value);
        var deviceId = Guid.Parse(user.FindFirst(AccessTokens.DeviceIdClaim)!.Value);
        var member = await members.GetMemberAsync(memberId, cancellationToken);
        return TypedResults.Ok(new MeResponse(member.Id, member.DisplayName, member.Role, deviceId));
    }
}
