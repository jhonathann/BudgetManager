using BudgetManager.Contracts.Budgeting;
using BudgetManager.Infrastructure.Budgeting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// The monthly view (#26): everyone signed in reads a month's targets, carry-over, spending and what is left, per
/// top-level category (<see cref="MonthOverview"/>). The month is in the address as yyyy-MM (<see cref="MonthAddress"/>).
/// </summary>
public static class OverviewEndpoints
{
    public static IEndpointRouteBuilder MapOverviewEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/overview/{month}", MonthAsync);
        return app;
    }

    private static async Task<Results<Ok<MonthOverviewResponse>, ValidationProblem>> MonthAsync(
        string month, MonthOverview overview, TimeProvider time, CancellationToken cancellationToken) =>
        MonthAddress.FirstDay(month, time) is { } first
            ? TypedResults.Ok(await overview.MonthAsync(first, cancellationToken))
            : MonthAddress.Problem();
}
