using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Infrastructure.Budgeting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// Budget allocations (D17, #23): everyone signed in reads a month's shares; only admins set them, and each save
/// goes to the admin audit log (it changes the month's targets and, through them, the carry-over). The month is in
/// the address as yyyy-MM (<see cref="MonthAddress"/>). The service's refusals become
/// problem responses in <see cref="Hosting.ErrorResponses"/>; these handlers check only the request's shape.
/// </summary>
public static class AllocationEndpoints
{
    public static IEndpointRouteBuilder MapAllocationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/allocations/{month}", MonthAsync);
        app.MapPut("/allocations/{month}", SetAsync).RequireAuthorization(MemberEndpoints.AdminPolicy);
        return app;
    }

    private static async Task<Results<Ok<AllocationMonthResponse>, ValidationProblem>> MonthAsync(
        string month, Allocations allocations, TimeProvider time, CancellationToken cancellationToken) =>
        MonthAddress.FirstDay(month, time) is { } first
            ? TypedResults.Ok(await allocations.MonthAsync(first, cancellationToken))
            : MonthAddress.Problem();

    private static async Task<Results<NoContent, ValidationProblem>> SetAsync(
        string month, AllocationMonthRequest request, ClaimsPrincipal user, Allocations allocations, AdminAudit audit, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (MonthAddress.FirstDay(month, time) is not { } first)
        {
            return MonthAddress.Problem();
        }

        if (request.Shares is not { } shares || shares.Any(s => s is null || s.CategoryId is null || s.Share is null))
        {
            return RequestShape.Problem(new Dictionary<string, string>
            {
                [nameof(AllocationMonthRequest.Shares)] = "The shares are required: each with its categoryId and share (0 to 1).",
            });
        }

        await allocations.SetAsync(first, [.. shares.Select(s => (s.CategoryId!.Value, s.Share!.Value))], cancellationToken);
        audit.AllocationsSet(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), first);
        return TypedResults.NoContent();
    }
}
