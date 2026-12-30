using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Wealth;

/// <summary>
/// The accounts' records (D35, #178): everyone signed in adds, edits and deletes them, one at a time or a day's at once
/// for «Actualizar saldos» (<see cref="AccountEntries"/>), each write logged (<see cref="AccountEntryAudit"/>). The
/// service's refusals become problem responses in <see cref="ErrorResponses"/>; these handlers check only the shape.
/// </summary>
public static class AccountEntryEndpoints
{
    private static readonly string AccountsField = ContractJson.FieldName(nameof(AccountDayRequest.Accounts));

    public static IEndpointRouteBuilder MapAccountEntryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/wealth/entries", AddAsync);
        app.MapPut("/wealth/entries/{entryId:guid}", UpdateAsync);
        app.MapDelete("/wealth/entries/{entryId:guid}", DeleteAsync);
        app.MapPut("/wealth/entries", SaveDayAsync);
        app.MapGet("/wealth/entries", DayAsync);
        return app;
    }

    /// <summary>Every account's record on a day, <c>?on=2026-11-30</c> (#181, «Actualizar saldos»).</summary>
    private static async Task<Results<Ok<IReadOnlyList<AccountDayRecordResponse>>, ValidationProblem>> DayAsync(
        string? on, WealthOverview wealth, CancellationToken cancellationToken) =>
        DateOnly.TryParseExact(on, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)
            ? TypedResults.Ok(await wealth.DayAsync(day, cancellationToken))
            : RequestShape.Problem(new Dictionary<string, string> { ["on"] = "A day as yyyy-MM-dd (e.g. 2026-11-30)." });

    /// <summary>Adds a record: 201 when new, 200 with the record saved before when it is a retry.</summary>
    private static async Task<Results<Created<AccountEntryResponse>, Ok<AccountEntryResponse>, ValidationProblem>> AddAsync(
        AccountEntryRequest request, ClaimsPrincipal user, AccountEntries entries, AccountEntryAudit audit, CancellationToken cancellationToken)
    {
        var missing = MissingValues(request.ValueBefore, request.Contribution);
        RequireDate(missing, request.RecordedOn);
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

    private static async Task<Results<NoContent, ValidationProblem>> UpdateAsync(
        Guid entryId, EditAccountEntryRequest request, ClaimsPrincipal user, AccountEntries entries, AccountEntryAudit audit, CancellationToken cancellationToken)
    {
        var missing = MissingValues(request.ValueBefore, request.Contribution);
        RequireDate(missing, request.RecordedOn);
        if (missing.Count > 0)
        {
            return RequestShape.Problem(missing);
        }

        await entries.UpdateAsync(entryId, new(request.RecordedOn!.Value, request.ValueBefore!.Value, request.Contribution!.Value), cancellationToken);
        audit.Edited(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entryId);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteAsync(
        Guid entryId, ClaimsPrincipal user, AccountEntries entries, AccountEntryAudit audit, CancellationToken cancellationToken)
    {
        await entries.DeleteAsync(entryId, cancellationToken);
        audit.Deleted(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entryId);
        return TypedResults.NoContent();
    }

    /// <summary>«Actualizar saldos»: several accounts' records on one date, all or none.</summary>
    private static async Task<Results<NoContent, ValidationProblem>> SaveDayAsync(
        AccountDayRequest request, ClaimsPrincipal user, AccountEntries entries, AccountEntryAudit audit, CancellationToken cancellationToken)
    {
        var missing = new Dictionary<string, string>();
        RequireDate(missing, request.RecordedOn);
        if (request.Accounts is null)
        {
            missing[nameof(AccountDayRequest.Accounts)] = "The accounts' values are required.";
        }

        var accounts = request.Accounts ?? [];
        for (var i = 0; i < accounts.Count; i++)
        {
            if (accounts[i] is not { } item)
            {
                missing[$"{AccountsField}[{i}]"] = "An account's value is required.";
                continue;
            }

            var itemMissing = MissingValues(item.ValueBefore, item.Contribution);
            if (item.AccountId is null)
            {
                itemMissing[nameof(AccountDayValueRequest.AccountId)] = "The account is required.";
            }

            foreach (var (field, message) in itemMissing)
            {
                missing[$"{AccountsField}[{i}].{ContractJson.FieldName(field)}"] = message;
            }
        }

        if (missing.Count > 0)
        {
            return RequestShape.Problem(missing);
        }

        var day = request.RecordedOn!.Value;
        var values = accounts.Select(a => new AccountDayValue(a.AccountId!.Value, a.ValueBefore!.Value, a.Contribution!.Value)).ToList();
        await entries.SaveDayAsync(day, values, AccessTokens.MemberId(user), cancellationToken);
        audit.DaySaved(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), day, [.. values.Select(a => a.AccountId)]);
        return TypedResults.NoContent();
    }

    /// <summary>A record's values it lacks (a contribution is sent as 0 when there's none).</summary>
    private static Dictionary<string, string> MissingValues(decimal? valueBefore, decimal? contribution)
    {
        var missing = new Dictionary<string, string>();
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

    private static void RequireDate(Dictionary<string, string> missing, DateOnly? recordedOn)
    {
        if (recordedOn is null)
        {
            missing[nameof(AccountEntryRequest.RecordedOn)] = "The date is required.";
        }
    }
}
