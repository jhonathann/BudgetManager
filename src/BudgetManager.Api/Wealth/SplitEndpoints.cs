using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Budgeting;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Wealth;

/// <summary>
/// The savings split's calculations (D35, #183): everyone signed in reads a month's and calculates a new one
/// (<see cref="SplitCalculations"/>), each logged (<see cref="SplitAudit"/>). The month is in the address as yyyy-MM
/// (<see cref="MonthAddress"/>). The service's refusals become problem responses in <see cref="ErrorResponses"/>; these
/// handlers check only the request's shape.
/// </summary>
public static class SplitEndpoints
{
    public static IEndpointRouteBuilder MapSplitEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/wealth/splits/{month}", MonthAsync);
        app.MapPost("/wealth/splits/{month}", CalculateAsync);
        return app;
    }

    /// <summary>A month's calculations, the last one first.</summary>
    private static async Task<Results<Ok<IReadOnlyList<SplitCalculationResponse>>, ValidationProblem>> MonthAsync(
        string month, SplitCalculations splits, TimeProvider time, CancellationToken cancellationToken) =>
        MonthAddress.FirstDay(month, time) is { } first
            ? TypedResults.Ok(await splits.MonthAsync(first, cancellationToken))
            : MonthAddress.Problem();

    /// <summary>Calculates a month's split: 201 when new, 200 with the one kept before when it is a retry.</summary>
    private static async Task<Results<Created<SplitCalculationResponse>, Ok<SplitCalculationResponse>, ValidationProblem>> CalculateAsync(
        string month, SplitCalculationRequest request, ClaimsPrincipal user, SplitCalculations splits, SplitAudit audit, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (MonthAddress.FirstDay(month, time) is not { } first)
        {
            return MonthAddress.Problem();
        }

        var missing = new Dictionary<string, string>();
        if (request.Id is null)
        {
            missing[nameof(SplitCalculationRequest.Id)] = "A new calculation's id is required: a UUID v7 made by the app.";
        }

        if (request.Amount is null)
        {
            missing[nameof(SplitCalculationRequest.Amount)] = "The amount to split is required.";
        }

        if (missing.Count > 0)
        {
            return RequestShape.Problem(missing);
        }

        var (calculation, created) = await splits.CalculateAsync(request.Id!.Value, first, request.Amount!.Value, AccessTokens.MemberId(user), cancellationToken);
        if (!created)
        {
            return TypedResults.Ok(calculation);
        }

        audit.Calculated(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), first, calculation.Id);
        return TypedResults.Created((string?)null, calculation);
    }
}
