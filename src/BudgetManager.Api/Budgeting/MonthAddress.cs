using BudgetManager.Api.Hosting;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Refusals;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// A budget month in an address (yyyy-MM, <see cref="Months"/>): only months entries may have are read
/// (<see cref="Dates"/>, today being the UTC date), so a typo or 9999-12 is a 400 rather than an empty month.
/// </summary>
internal static class MonthAddress
{
    /// <summary>The month's first day, if the text names a month entries may have.</summary>
    public static DateOnly? FirstDay(string? month, TimeProvider time) =>
        Months.Parse(month) is { } first && Dates.IsValid(first, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime)) ? first : null;

    /// <summary>The refusal for anything else, at <c>month</c>.</summary>
    public static ValidationProblem Problem() =>
        RequestShape.Problem(new Dictionary<string, string> { ["month"] = "A month as yyyy-MM (e.g. 2026-12), from 2000-01 to a year from now." });
}
