using BudgetManager.Contracts.Auth;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Auth;

public static class PairingEndpoints
{
    public const string RateLimitPolicy = "pairing";
    public const int MaxDeviceNameLength = 100;
    public const string InvalidCodeMessage = "The pairing code is invalid or has expired.";

    public static IEndpointRouteBuilder MapPairingEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonymous by design: a device has no credentials until it pairs. Rate-limited against guessing.
        app.MapPost("/pairing/redeem", RedeemAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    private static async Task<Results<Ok<RedeemPairingCodeResponse>, ValidationProblem, ProblemHttpResult>> RedeemAsync(
        RedeemPairingCodeRequest request, PairingService pairing, HttpContext http, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var deviceName = request.DeviceName?.Trim();
        if (string.IsNullOrEmpty(deviceName) || deviceName.Length > MaxDeviceNameLength)
        {
            errors["deviceName"] = [$"A device name needs 1 to {MaxDeviceNameLength} characters."];
        }

        // An unknown platform never gets here: reading the body refuses it (400). Missing is checked here.
        if (request.Platform is null)
        {
            errors["platform"] = ["The platform must be 'android' or 'web'."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var paired = await pairing.RedeemAsync(request.Code, deviceName!, request.Platform!.Value, cancellationToken);
        if (paired is null)
        {
            // The same answer for unknown, used, expired and deactivated: nothing to learn by guessing.
            return TypedResults.Problem(title: InvalidCodeMessage, statusCode: StatusCodes.Status400BadRequest);
        }

        http.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(new RedeemPairingCodeResponse(paired.DeviceId, paired.MemberId, paired.DeviceToken));
    }
}
