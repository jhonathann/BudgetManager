using System.Text.Json;
using System.Text.Json.Serialization;

namespace BudgetManager.Contracts;

/// <summary>
/// The wire format, in one place for the API and the apps: web defaults (camelCase), and enums as snake_case
/// strings (<c>"token_reuse"</c>), the same names as in the database. Numbers for enums are refused.
/// </summary>
public static class ContractJson
{
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        return options;
    }
}
