using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Auth;

public static class PairingEndpoints
{
    public const string InvalidCodeMessage = PairingProblems.InvalidCode;

    public static IEndpointRouteBuilder MapPairingEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonymous by design: a device has no credentials until it pairs. Rate-limited against guessing.
        app.MapPost("/pairing/redeem", RedeemAsync).AllowAnonymous().RequirePairingLimits();
        return app;
    }

    private static async Task<Results<Ok<RedeemPairingCodeResponse>, ValidationProblem, ProblemHttpResult>> RedeemAsync(
        RedeemPairingCodeRequest request, PairingService pairing, HttpResponse response, CancellationToken cancellationToken)
    {
        // An unknown platform never gets here: reading the body refuses it (400). Missing is checked here; the device
        // name's rule is the service's (a refusal, 400 under deviceName).
        if (request.Platform is not { } platform)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["platform"] = ["The platform must be 'android' or 'web'."] });
        }

        var paired = await pairing.RedeemAsync(request.Code, request.DeviceName, platform, cancellationToken);
        if (paired is null)
        {
            // The same answer for unknown, used, expired and deactivated: nothing to learn by guessing.
            return TypedResults.Problem(title: InvalidCodeMessage, statusCode: StatusCodes.Status400BadRequest);
        }

        // A browser keeps its token in a cookie its scripts can't read (D15); the Android app gets it in the body.
        if (platform == DevicePlatform.Web)
        {
            DeviceCookie.Write(response, paired.DeviceToken);
            return TypedResults.Ok(new RedeemPairingCodeResponse(paired.DeviceId, paired.MemberId, DeviceToken: null));
        }

        return TypedResults.Ok(new RedeemPairingCodeResponse(paired.DeviceId, paired.MemberId, paired.DeviceToken));
    }
}
