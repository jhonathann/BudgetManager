using System.Globalization;
using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Infrastructure.Budgeting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// Income (D14, #22): everyone signed in reads a month's income and records, edits and deletes any entry (the
/// budget is pooled). The service's refusals become problem responses in <see cref="Hosting.ErrorResponses"/>;
/// these handlers check only the request's shape.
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

    /// <summary>A month's income: <c>?month=2026-12</c>.</summary>
    private static async Task<Results<Ok<IncomeMonthResponse>, ValidationProblem>> MonthAsync(string? month, IncomeEntries income, CancellationToken cancellationToken) =>
        DateOnly.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
            ? TypedResults.Ok(await income.MonthAsync(first.Year, first.Month, cancellationToken))
            : Missing(new() { [nameof(month)] = "The month is required, as yyyy-MM (e.g. 2026-12)." });

    private static async Task<Results<Created<IncomeEntryResponse>, ValidationProblem>> AddAsync(
        IncomeEntryRequest request, ClaimsPrincipal user, IncomeEntries income, CancellationToken cancellationToken) =>
        Values(request) is { } values
            ? TypedResults.Created((string?)null, await income.AddAsync(values, AccessTokens.MemberId(user), cancellationToken))
            : MissingFields(request);

    private static async Task<Results<NoContent, ValidationProblem>> UpdateAsync(
        Guid entryId, IncomeEntryRequest request, IncomeEntries income, CancellationToken cancellationToken)
    {
        if (Values(request) is not { } values)
        {
            return MissingFields(request);
        }

        await income.UpdateAsync(entryId, values, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteAsync(Guid entryId, IncomeEntries income, CancellationToken cancellationToken)
    {
        await income.DeleteAsync(entryId, cancellationToken);
        return TypedResults.NoContent();
    }

    /// <summary>The values, when the request has every required field (kind, date received, amount).</summary>
    private static IncomeValues? Values(IncomeEntryRequest request) =>
        request is { Kind: { } kind, ReceivedOn: { } receivedOn, Amount: { } amount }
            ? new IncomeValues(request.MemberId, kind, receivedOn, amount, request.Description)
            : null;

    /// <summary>Every required field the request lacks, at once.</summary>
    private static ValidationProblem MissingFields(IncomeEntryRequest request)
    {
        var missing = new Dictionary<string, string>();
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

        return Missing(missing);
    }

    private static ValidationProblem Missing(Dictionary<string, string> fields) =>
        TypedResults.ValidationProblem(fields.ToDictionary(f => ContractJson.FieldName(f.Key), f => new[] { f.Value }));
}
