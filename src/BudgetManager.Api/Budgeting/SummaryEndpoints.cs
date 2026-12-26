using BudgetManager.Contracts.Budgeting;
using BudgetManager.Infrastructure.Budgeting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// «Resumen»'s year view (D34, #153): everyone signed in reads a year's income, targets and spending, month by month
/// (<see cref="YearSummary"/>). The year is in the address as yyyy (<see cref="YearAddress"/>).
/// </summary>
public static class SummaryEndpoints
{
    public static IEndpointRouteBuilder MapSummaryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/summary/{year}", YearAsync);
        return app;
    }

    private static async Task<Results<Ok<YearSummaryResponse>, ValidationProblem>> YearAsync(
        string year, YearSummary summary, TimeProvider time, CancellationToken cancellationToken) =>
        YearAddress.Year(year, time) is { } y
            ? TypedResults.Ok(await summary.YearAsync(y, cancellationToken))
            : YearAddress.Problem();
}
