using System.Globalization;
using BudgetManager.Api.Hosting;
using BudgetManager.Domain.Refusals;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Budgeting;

/// <summary>
/// A budget year in an address (yyyy): only years entries may have are read (<see cref="Dates"/>: from 2000 to a year
/// from today), so a typo or 9999 is a 400 rather than an empty year.
/// </summary>
internal static class YearAddress
{
    /// <summary>The year, if the text names one entries may have.</summary>
    public static int? Year(string? year, TimeProvider time) =>
        year is { Length: 4 } && year.All(char.IsAsciiDigit)
        && int.Parse(year, CultureInfo.InvariantCulture) is var y
        && y >= Dates.Earliest.Year && y <= Dates.Latest(Dates.Today(time)).Year
            ? y
            : null;

    /// <summary>The refusal for anything else, at <c>year</c>.</summary>
    public static ValidationProblem Problem() =>
        RequestShape.Problem(new Dictionary<string, string> { ["year"] = "A year as yyyy (e.g. 2026), from 2000 to a year from now." });
}
