using System.Text.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// Reading back what the device kept (<see cref="IDeviceMemory"/>): strictly, since the device may hold anything (an
/// older build's shape, a hand edit, another script on the site). Every field there, no null where the contract has
/// none, and whole by the reader's own rule (ids, names, each item of a list: the JSON reader checks fields, not a
/// list's items); anything else is nothing kept, never an error.
/// </summary>
public static class KeptText
{
    private static readonly JsonSerializerOptions Strict = new(ContractJson.Options)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>What <paramref name="text"/> holds, or null: none, or not a whole <typeparamref name="T"/> this app wrote.</summary>
    public static T? Read<T>(string? text, Func<T, bool> whole)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(whole);
        try
        {
            return text is not null && JsonSerializer.Deserialize<T>(text, Strict) is { } value && whole(value) ? value : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null; // not JSON, or not text JSON can be read from (a lone surrogate)
        }
    }

    /// <summary>The text to keep for <paramref name="value"/>, in the contracts' shape.</summary>
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, ContractJson.Options);
}
