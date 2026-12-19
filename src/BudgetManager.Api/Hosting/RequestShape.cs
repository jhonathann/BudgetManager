using BudgetManager.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Hosting;

/// <summary>
/// The 400 for a request whose shape is wrong (D25: endpoints check only shape; rules are refusals): every missing
/// or malformed field at once, named as on the wire.
/// </summary>
public static class RequestShape
{
    /// <param name="fields">Each field (its contract property name) and what's wrong with it.</param>
    public static ValidationProblem Problem(IReadOnlyDictionary<string, string> fields) =>
        TypedResults.ValidationProblem(fields.ToDictionary(f => ContractJson.FieldName(f.Key), f => new[] { f.Value }));
}
