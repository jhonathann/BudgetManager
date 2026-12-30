using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Budgeting;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Wealth;

/// <summary>
/// «Patrimonio» (D35, #178): everyone signed in reads every account with its figures and net worth, and one account
/// with its records (<see cref="WealthOverview"/>); only admins add, edit, archive and restore accounts
/// (<see cref="WealthAccounts"/>), and editing, archiving and restoring are written to the admin audit log. The records
/// themselves are <see cref="AccountEntryEndpoints"/>. The services'
/// refusals become problem responses in <see cref="ErrorResponses"/>; these handlers check only the request's shape.
/// </summary>
public static class WealthEndpoints
{
    public static IEndpointRouteBuilder MapWealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/wealth", ReadAsync);
        app.MapGet("/wealth/accounts/{accountId:guid}", AccountAsync);
        app.MapGet("/wealth/logged-contributions", LoggedContributionsAsync);

        var admin = app.MapGroup("/").RequireAuthorization(MemberEndpoints.AdminPolicy);
        admin.MapPost("/wealth/accounts", AddAccountAsync);
        admin.MapPut("/wealth/accounts/{accountId:guid}", UpdateAccountAsync);
        admin.MapPost("/wealth/accounts/{accountId:guid}/archive", ArchiveAccountAsync);
        admin.MapPost("/wealth/accounts/{accountId:guid}/restore", RestoreAccountAsync);
        return app;
    }

    private static async Task<Ok<WealthResponse>> ReadAsync(WealthOverview wealth, CancellationToken cancellationToken) =>
        TypedResults.Ok(await wealth.ReadAsync(cancellationToken));

    /// <summary>What was logged in a month for each account its savings rubros feed: <c>?month=2026-11</c> (#181).</summary>
    private static async Task<Results<Ok<IReadOnlyList<LoggedContributionResponse>>, ValidationProblem>> LoggedContributionsAsync(
        string? month, WealthOverview wealth, TimeProvider time, CancellationToken cancellationToken) =>
        MonthAddress.FirstDay(month, time) is { } first
            ? TypedResults.Ok(await wealth.LoggedContributionsAsync(first, cancellationToken))
            : MonthAddress.Problem();

    private static async Task<Ok<AccountDetailResponse>> AccountAsync(Guid accountId, WealthOverview wealth, CancellationToken cancellationToken) =>
        TypedResults.Ok(await wealth.AccountAsync(accountId, cancellationToken));

    private static async Task<Results<Created<AccountResponse>, ValidationProblem>> AddAccountAsync(
        AccountRequest request, WealthAccounts accounts, CancellationToken cancellationToken) =>
        Values(request) is { } values
            ? TypedResults.Created((string?)null, await accounts.AddAsync(values, cancellationToken))
            : MissingKind();

    private static async Task<Results<NoContent, ValidationProblem>> UpdateAccountAsync(
        Guid accountId, AccountRequest request, ClaimsPrincipal user, WealthAccounts accounts, AdminAudit audit, CancellationToken cancellationToken)
    {
        if (Values(request) is not { } values)
        {
            return MissingKind();
        }

        await accounts.UpdateAsync(accountId, values, cancellationToken);
        audit.AccountEdited(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), accountId);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> ArchiveAccountAsync(Guid accountId, ClaimsPrincipal user, WealthAccounts accounts, AdminAudit audit, CancellationToken cancellationToken)
    {
        if (await accounts.ArchiveAsync(accountId, cancellationToken))
        {
            audit.AccountArchived(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), accountId);
        }

        return TypedResults.NoContent();
    }

    private static async Task<NoContent> RestoreAccountAsync(Guid accountId, ClaimsPrincipal user, WealthAccounts accounts, AdminAudit audit, CancellationToken cancellationToken)
    {
        if (await accounts.RestoreAsync(accountId, cancellationToken))
        {
            audit.AccountRestored(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), accountId);
        }

        return TypedResults.NoContent();
    }

    /// <summary>The request's values, or null when its kind is missing.</summary>
    private static AccountValues? Values(AccountRequest request) =>
        request.Kind is { } kind
            ? new(request.Name, kind, request.Institution, request.OwnerMemberId, request.FollowsReturn, request.FixedMonthlyContribution)
            : null;

    private static ValidationProblem MissingKind() =>
        RequestShape.Problem(new Dictionary<string, string> { [nameof(AccountRequest.Kind)] = "The account's kind is required." });
}
