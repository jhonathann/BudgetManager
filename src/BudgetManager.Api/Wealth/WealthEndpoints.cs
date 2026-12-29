using BudgetManager.Contracts.Wealth;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Wealth;

/// <summary>
/// «Patrimonio» (D35, #178): everyone signed in reads every account with its figures and net worth, and one account
/// with its records (<see cref="WealthOverview"/>); a missing account is a 404 (<c>ErrorResponses</c>).
/// </summary>
public static class WealthEndpoints
{
    public static IEndpointRouteBuilder MapWealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/wealth", ReadAsync);
        app.MapGet("/wealth/accounts/{accountId:guid}", AccountAsync);
        return app;
    }

    private static async Task<Ok<WealthResponse>> ReadAsync(WealthOverview wealth, CancellationToken cancellationToken) =>
        TypedResults.Ok(await wealth.ReadAsync(cancellationToken));

    private static async Task<Ok<AccountDetailResponse>> AccountAsync(Guid accountId, WealthOverview wealth, CancellationToken cancellationToken) =>
        TypedResults.Ok(await wealth.AccountAsync(accountId, cancellationToken));
}
