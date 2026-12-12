using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;

namespace BudgetManager.Api.Auth;

/// <summary>What a new device sends to pair itself (D15).</summary>
public sealed record RedeemPairingCodeRequest(string? Code, string? DeviceName, string? Platform);

/// <summary>The device token is returned only in this response, once. The device stores it securely.</summary>
public sealed record RedeemPairingCodeResponse(Guid DeviceId, Guid MemberId, string DeviceToken);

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

    private static async Task<IResult> RedeemAsync(
        RedeemPairingCodeRequest request, PairingService pairing, HttpContext http, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var deviceName = request.DeviceName?.Trim();
        if (string.IsNullOrEmpty(deviceName) || deviceName.Length > MaxDeviceNameLength)
        {
            errors["deviceName"] = [$"A device name needs 1 to {MaxDeviceNameLength} characters."];
        }

        var platform = ParsePlatform(request.Platform);
        if (platform is null)
        {
            errors["platform"] = ["The platform must be 'android' or 'web'."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var paired = await pairing.RedeemAsync(request.Code, deviceName!, platform!.Value, cancellationToken);
        if (paired is null)
        {
            // The same answer for unknown, used, expired and deactivated: nothing to learn by guessing.
            return Results.Problem(title: InvalidCodeMessage, statusCode: StatusCodes.Status400BadRequest);
        }

        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new RedeemPairingCodeResponse(paired.DeviceId, paired.MemberId, paired.DeviceToken));
    }

    internal static DevicePlatform? ParsePlatform(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "android" => DevicePlatform.Android,
        "web" => DevicePlatform.Web,
        _ => null,
    };
}
