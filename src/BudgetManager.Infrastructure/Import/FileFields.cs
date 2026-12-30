using BudgetManager.Contracts;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Infrastructure.Import;

/// <summary>What an import file's checks share: a field's name on the wire, and a refusal where a value is missing.</summary>
internal static class FileFields
{
    public static string Field(string property) => ContractJson.FieldName(property);

    /// <summary>A list's items, each with its place in the file; a missing list or item is refused there.</summary>
    public static List<(T Item, string Field)> Items<T>(IReadOnlyList<T?>? items, string field)
        where T : class =>
        [.. Required(items, field).Select((item, i) => (Required(item, $"{field}[{i}]"), $"{field}[{i}]"))];

    public static T Required<T>(T? value, string field)
        where T : class =>
        value ?? throw Missing(field);

    public static T Required<T>(T? value, string field)
        where T : struct =>
        value ?? throw Missing(field);

    private static InvalidValueException Missing(string field) => new(field, "Missing.");
}
