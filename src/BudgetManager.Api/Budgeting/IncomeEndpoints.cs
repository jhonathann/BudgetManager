using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Budgeting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// Income (D14, #22): everyone signed in reads a month's income and records, edits and deletes any entry (the
/// budget is pooled); edits and deletes are logged (<see cref="IncomeAudit"/>). The service's refusals become problem
/// responses in <see cref="Hosting.ErrorResponses"/>; these handlers check only the request's shape.
/// </summary>
public static class IncomeEndpoints
{
    public static IEndpointRouteBuilder MapIncomeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/income", MonthAsync);
        app.MapPost("/income", AddAsync);
        app.MapPut("/income/{entryId:guid}", UpdateAsync);
        app.MapDelete("/income/{entryId:guid}", DeleteAsync);
        return app;
    }

    /// <summary>A month's income: <c>?month=2026-12</c>, within the dates entries may have (<see cref="Dates"/>).</summary>
    private static async Task<Results<Ok<IncomeMonthResponse>, ValidationProblem>> MonthAsync(
        string? month, IncomeEntries income, TimeProvider time, CancellationToken cancellationToken) =>
        Months.Parse(month) is { } first && Dates.IsValid(first, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime))
            ? TypedResults.Ok(await income.MonthAsync(first, cancellationToken))
            : RequestShape.Problem(new Dictionary<string, string> { [nameof(month)] = "The month is required, as yyyy-MM (e.g. 2026-12), from 2000 to a year from now." });

    /// <summary>Records an entry: 201 when new, 200 with the entry saved before when it is a retry.</summary>
    private static async Task<Results<Created<IncomeEntryResponse>, Ok<IncomeEntryResponse>, ValidationProblem>> AddAsync(
        IncomeEntryRequest request, ClaimsPrincipal user, IncomeEntries income, CancellationToken cancellationToken)
    {
        if (Missing(request, newEntry: true) is { Count: > 0 } missing)
        {
            return RequestShape.Problem(missing);
        }

        var (entry, created) = await income.AddAsync(request.Id!.Value, Values(request), AccessTokens.MemberId(user), cancellationToken);
        return created ? TypedResults.Created((string?)null, entry) : TypedResults.Ok(entry);
    }

    private static async Task<Results<NoContent, ValidationProblem>> UpdateAsync(
        Guid entryId, IncomeEntryRequest request, ClaimsPrincipal user, IncomeEntries income, IncomeAudit audit, CancellationToken cancellationToken)
    {
        if (Missing(request, newEntry: false) is { Count: > 0 } missing)
        {
            return RequestShape.Problem(missing);
        }

        await income.UpdateAsync(entryId, Values(request), cancellationToken);
        audit.Edited(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entryId);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteAsync(
        Guid entryId, ClaimsPrincipal user, IncomeEntries income, IncomeAudit audit, CancellationToken cancellationToken)
    {
        await income.DeleteAsync(entryId, cancellationToken);
        audit.Deleted(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), entryId);
        return TypedResults.NoContent();
    }

    /// <summary>Every required field the request lacks (a new entry also needs its id), with what to send.</summary>
    private static Dictionary<string, string> Missing(IncomeEntryRequest request, bool newEntry)
    {
        var missing = new Dictionary<string, string>();
        if (newEntry && request.Id is null)
        {
            missing[nameof(IncomeEntryRequest.Id)] = "A new entry's id is required: a UUID v7 made by the app.";
        }

        if (request.Kind is null)
        {
            missing[nameof(IncomeEntryRequest.Kind)] = "The kind is required: salary, bonus or other.";
        }

        if (request.ReceivedOn is null)
        {
            missing[nameof(IncomeEntryRequest.ReceivedOn)] = "The date received is required.";
        }

        if (request.Amount is null)
        {
            missing[nameof(IncomeEntryRequest.Amount)] = "The amount is required.";
        }

        return missing;
    }

    /// <summary>The values of a request with every required field (see <see cref="Missing"/>).</summary>
    private static IncomeEntryValues Values(IncomeEntryRequest request) =>
        new(request.MemberId, request.Kind!.Value, request.ReceivedOn!.Value, request.Amount!.Value, request.Description);
}
