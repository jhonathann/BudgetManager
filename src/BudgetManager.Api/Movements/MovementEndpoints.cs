using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Budgeting;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts.Movements;
using BudgetManager.Infrastructure.Movements;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Movements;

/// <summary>
/// Movements (D17, #24): everyone signed in reads a month's movements and logs, edits and deletes any of them (the
/// budget is pooled); additions, edits and deletes are logged (<see cref="MovementAudit"/>). The service's refusals become
/// problem responses in <see cref="Hosting.ErrorResponses"/>; these handlers check only the request's shape.
/// </summary>
public static class MovementEndpoints
{
    public static IEndpointRouteBuilder MapMovementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/movements", MonthAsync);
        app.MapPost("/movements", AddAsync);
        app.MapPut("/movements/{movementId:guid}", UpdateAsync);
        app.MapDelete("/movements/{movementId:guid}", DeleteAsync);
        return app;
    }

    /// <summary>
    /// A month's movements: <c>?month=2026-12</c> (<see cref="MonthAddress"/>), with the signed-in member's «Recientes»
    /// (<c>RecentRubros</c>, #91).
    /// </summary>
    private static async Task<Results<Ok<MovementMonthResponse>, ValidationProblem>> MonthAsync(
        string? month, ClaimsPrincipal user, MovementLedger movements, TimeProvider time, CancellationToken cancellationToken) =>
        MonthAddress.FirstDay(month, time) is { } first
            ? TypedResults.Ok(await movements.MonthAsync(first, AccessTokens.MemberId(user), cancellationToken))
            : MonthAddress.Problem();

    /// <summary>Logs a movement: 201 when new, 200 with the movement saved before when it is a retry.</summary>
    private static async Task<Results<Created<MovementResponse>, Ok<MovementResponse>, ValidationProblem>> AddAsync(
        MovementRequest request, ClaimsPrincipal user, MovementLedger movements, MovementAudit audit, CancellationToken cancellationToken)
    {
        if (Missing(request, newMovement: true) is { Count: > 0 } missing)
        {
            return RequestShape.Problem(missing);
        }

        var (movement, created) = await movements.AddAsync(request.Id!.Value, Values(request), AccessTokens.MemberId(user), cancellationToken);
        if (!created)
        {
            return TypedResults.Ok(movement);
        }

        audit.Added(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), movement.Id);
        return TypedResults.Created((string?)null, movement);
    }

    private static async Task<Results<NoContent, ValidationProblem>> UpdateAsync(
        Guid movementId, MovementRequest request, ClaimsPrincipal user, MovementLedger movements, MovementAudit audit, CancellationToken cancellationToken)
    {
        if (Missing(request, newMovement: false) is { Count: > 0 } missing)
        {
            return RequestShape.Problem(missing);
        }

        await movements.UpdateAsync(movementId, Values(request), cancellationToken);
        audit.Edited(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), movementId);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteAsync(
        Guid movementId, ClaimsPrincipal user, MovementLedger movements, MovementAudit audit, CancellationToken cancellationToken)
    {
        await movements.DeleteAsync(movementId, cancellationToken);
        audit.Deleted(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), movementId);
        return TypedResults.NoContent();
    }

    /// <summary>Every required field the request lacks (a new movement also needs its id), with what to send.</summary>
    private static Dictionary<string, string> Missing(MovementRequest request, bool newMovement)
    {
        var missing = new Dictionary<string, string>();
        if (newMovement && request.Id is null)
        {
            missing[nameof(MovementRequest.Id)] = "A new movement's id is required: a UUID v7 made by the app.";
        }

        if (request.RubroId is null)
        {
            missing[nameof(MovementRequest.RubroId)] = "The rubro is required.";
        }

        if (request.OccurredOn is null)
        {
            missing[nameof(MovementRequest.OccurredOn)] = "The date is required.";
        }

        if (request.Amount is null)
        {
            missing[nameof(MovementRequest.Amount)] = "The amount is required: positive for a purchase, negative for a refund.";
        }

        return missing;
    }

    /// <summary>The values of a request with every required field (see <see cref="Missing"/>).</summary>
    private static MovementValues Values(MovementRequest request) =>
        new(request.RubroId!.Value, request.OccurredOn!.Value, request.Amount!.Value, request.Merchant, request.Note);
}
