using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Wealth;

/// <summary>
/// «Patrimonio» (D35, #178): everyone signed in reads every account with its figures and net worth, and one account
/// with its records (<see cref="WealthOverview"/>), and adds, edits and deletes records, one at a time or a day's at
/// once for «Actualizar saldos» (<see cref="AccountEntries"/>, written to <see cref="RecordAudit"/>); only admins add,
/// edit, archive and restore accounts
/// (<see cref="WealthAccounts"/>), and editing, archiving and restoring are written to the admin audit log. The services'
/// refusals become problem responses in <see cref="ErrorResponses"/>; these handlers check only the request's shape.
/// </summary>
public static class WealthEndpoints
{
    public static IEndpointRouteBuilder MapWealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/wealth", ReadAsync);
        app.MapGet("/wealth/accounts/{accountId:guid}", AccountAsync);
        app.MapPost("/wealth/entries", AddEntryAsync);
        app.MapPut("/wealth/entries/{entryId:guid}", UpdateEntryAsync);
        app.MapDelete("/wealth/entries/{entryId:guid}", DeleteEntryAsync);
        app.MapPut("/wealth/entries", SaveDayAsync);

        var admin = app.MapGroup("/").RequireAuthorization(MemberEndpoints.AdminPolicy);
        admin.MapPost("/wealth/accounts", AddAccountAsync);
        admin.MapPut("/wealth/accounts/{accountId:guid}", UpdateAccountAsync);
        admin.MapPost("/wealth/accounts/{accountId:guid}/archive", ArchiveAccountAsync);
        admin.MapPost("/wealth/accounts/{accountId:guid}/restore", RestoreAccountAsync);
        return app;
    }

    private static async Task<Ok<WealthResponse>> ReadAsync(WealthOverview wealth, CancellationToken cancellationToken) =>
        TypedResults.Ok(await wealth.ReadAsync(cancellationToken));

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

    /// <summary>Adds a record: 201 when new, 200 with the record saved before when it is a retry.</summary>
    private static async Task<Results<Created<AccountEntryResponse>, Ok<AccountEntryResponse>, ValidationProblem>> AddEntryAsync(
        AccountEntryRequest request, ClaimsPrincipal user, AccountEntries entries, RecordAudit audit, CancellationToken cancellationToken)
    {
        var missing = Missing(request.RecordedOn, request.ValueBefore, request.Contribution);
        if (request.Id is null)
        {
            missing[nameof(AccountEntryRequest.Id)] = "A new record's id is required: a UUID v7 made by the app.";
        }

        if (request.AccountId is null)
        {
            missing[nameof(AccountEntryRequest.AccountId)] = "The account is required.";
        }

        if (missing.Count > 0)
        {
            return RequestShape.Problem(missing);
        }

        var (entry, created) = await entries.AddAsync(
            request.Id!.Value, request.AccountId!.Value, new(request.RecordedOn!.Value, request.ValueBefore!.Value, request.Contribution!.Value),
            AccessTokens.MemberId(user), cancellationToken);
        if (!created)
        {
            return TypedResults.Ok(entry);
        }

        audit.Added(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entry.Id);
        return TypedResults.Created((string?)null, entry);
    }

    private static async Task<Results<NoContent, ValidationProblem>> UpdateEntryAsync(
        Guid entryId, AccountEntryEditRequest request, ClaimsPrincipal user, AccountEntries entries, RecordAudit audit, CancellationToken cancellationToken)
    {
        if (Missing(request.RecordedOn, request.ValueBefore, request.Contribution) is { Count: > 0 } missing)
        {
            return RequestShape.Problem(missing);
        }

        await entries.UpdateAsync(entryId, new(request.RecordedOn!.Value, request.ValueBefore!.Value, request.Contribution!.Value), cancellationToken);
        audit.Edited(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entryId);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteEntryAsync(
        Guid entryId, ClaimsPrincipal user, AccountEntries entries, RecordAudit audit, CancellationToken cancellationToken)
    {
        await entries.DeleteAsync(entryId, cancellationToken);
        audit.Deleted(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entryId);
        return TypedResults.NoContent();
    }

    /// <summary>«Actualizar saldos»: several accounts' records on one date, all or none.</summary>
    private static async Task<Results<NoContent, ValidationProblem>> SaveDayAsync(
        AccountDayRequest request, ClaimsPrincipal user, AccountEntries entries, RecordAudit audit, CancellationToken cancellationToken)
    {
        var missing = new Dictionary<string, string>();
        if (request.RecordedOn is null)
        {
            missing[nameof(AccountDayRequest.RecordedOn)] = "The date is required.";
        }

        if (request.Accounts is null)
        {
            missing[nameof(AccountDayRequest.Accounts)] = "The accounts' values are required.";
        }

        var accounts = request.Accounts ?? [];
        for (var i = 0; i < accounts.Count; i++)
        {
            var item = Missing(recordedOn: DateOnly.MinValue, accounts[i]?.ValueBefore, accounts[i] is null ? 0m : accounts[i].Contribution);
            if (accounts[i]?.AccountId is null)
            {
                item[nameof(AccountDayValueRequest.AccountId)] = "The account is required.";
            }

            foreach (var (field, message) in item)
            {
                missing[$"accounts[{i}].{ContractJson.FieldName(field)}"] = message;
            }
        }

        if (missing.Count > 0)
        {
            return RequestShape.Problem(missing);
        }

        var day = request.RecordedOn!.Value;
        var saved = await entries.SaveDayAsync(day, [.. accounts.Select(a => new AccountDayValue(a.AccountId!.Value, a.ValueBefore!.Value, a.Contribution!.Value))], AccessTokens.MemberId(user), cancellationToken);
        audit.DaySaved(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), day, saved);
        return TypedResults.NoContent();
    }

    /// <summary>The record's required fields it lacks (a contribution is sent as 0 when there's none).</summary>
    private static Dictionary<string, string> Missing(DateOnly? recordedOn, decimal? valueBefore, decimal? contribution)
    {
        var missing = new Dictionary<string, string>();
        if (recordedOn is null)
        {
            missing[nameof(AccountEntryRequest.RecordedOn)] = "The date is required.";
        }

        if (valueBefore is null)
        {
            missing[nameof(AccountEntryRequest.ValueBefore)] = "The value before the day's contribution is required.";
        }

        if (contribution is null)
        {
            missing[nameof(AccountEntryRequest.Contribution)] = "The contribution is required: 0 when there's none.";
        }

        return missing;
    }

    /// <summary>The request's values, or null when its kind is missing.</summary>
    private static AccountValues? Values(AccountRequest request) =>
        request.Kind is { } kind
            ? new(request.Name, kind, request.Institution, request.OwnerMemberId, request.FollowsReturn, request.FixedMonthlyContribution)
            : null;

    private static ValidationProblem MissingKind() =>
        RequestShape.Problem(new Dictionary<string, string> { [nameof(AccountRequest.Kind)] = "The account's kind is required." });
}
