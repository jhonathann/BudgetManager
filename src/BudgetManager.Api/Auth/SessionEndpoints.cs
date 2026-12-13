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
        // Anonymous by design: the device token (in the body, or a browser's cookie) is the credential.
        app.MapPost("/auth/token", TokenAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        app.MapPost("/auth/sign-out", SignOutAsync);

        // The first endpoint that needs a signed-in device (all do, unless they say otherwise).
        app.MapGet("/me", MeAsync);
        return app;
    }

    private static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> TokenAsync(
        TokenRequest request, DeviceSessions sessions, AccessTokens accessTokens, HttpContext http, CancellationToken cancellationToken)
    {
        // The Android app sends its token in the body; a browser sends {} and its cookie carries the token. The
        // next token goes back the same way it came.
        var fromCookie = request.DeviceToken is null;
        var session = await sessions.RotateAsync(fromCookie ? DeviceCookie.Read(http.Request) : request.DeviceToken, cancellationToken);
        if (session is null)
        {
            if (fromCookie)
            {
                DeviceCookie.Delete(http.Response); // it's no good: the app shows pairing again
            }

            return TypedResults.Problem(title: InvalidTokenMessage, statusCode: StatusCodes.Status401Unauthorized);
        }

        var (accessToken, expiresAt) = accessTokens.Issue(session);
        if (fromCookie)
        {
            DeviceCookie.Write(http.Response, session.DeviceToken);
            return TypedResults.Ok(new TokenResponse(accessToken, expiresAt, DeviceToken: null));
        }

        return TypedResults.Ok(new TokenResponse(accessToken, expiresAt, session.DeviceToken));
    }

    /// <summary>
    /// Signs this device out for good (D15): it is revoked, so its tokens stop working, and a browser's cookie is
    /// deleted. Coming back takes a new pairing code. Needs the device's access token, which no other site has.
    /// </summary>
    private static async Task<NoContent> SignOutAsync(
        ClaimsPrincipal user, DeviceSessions sessions, HttpResponse response, CancellationToken cancellationToken)
    {
        await sessions.SignOutAsync(Guid.Parse(user.FindFirst(AccessTokens.DeviceIdClaim)!.Value), cancellationToken);
        DeviceCookie.Delete(response);
        return TypedResults.NoContent();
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
