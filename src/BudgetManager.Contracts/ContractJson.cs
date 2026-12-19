using System.Text.Json;
using System.Text.Json.Serialization;

namespace BudgetManager.Contracts;

/// <summary>
/// The wire format, in one place for the API and the apps: web defaults (camelCase), and enums as snake_case
/// strings (<c>"token_reuse"</c>), the same names as in the database. Names match without regard to case;
/// numbers and comma-separated combinations are refused.
/// </summary>
public static class ContractJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>
    /// A contract property's name as it is spelled on the wire, e.g. <c>FieldName(nameof(CategoryRequest.OpeningBalance))</c>
    /// → <c>openingBalance</c>: what refusals put under a field must match what forms send (D25).
    /// </summary>
    public static string FieldName(string property) => JsonNamingPolicy.CamelCase.ConvertName(property);

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Converters.Add(new StrictEnumConverterFactory());
        return options;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    /// <summary>
    /// The built-in snake_case enum converter, minus its leniency: it reads <c>"android, web"</c> as a flags
    /// combination, which for a plain enum is another value or one with no name at all.
    /// </summary>
    private sealed class StrictEnumConverterFactory : JsonConverterFactory
    {
        private readonly JsonStringEnumConverter _inner = new(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false);

        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(
                typeof(StrictEnumConverter<>).MakeGenericType(typeToConvert),
                _inner.CreateConverter(typeToConvert, options))!;
    }

    private sealed class StrictEnumConverter<TEnum>(JsonConverter inner) : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        private readonly JsonConverter<TEnum> _inner = (JsonConverter<TEnum>)inner;

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            // The decoded string, so an escaped comma (\u002c) is caught too. Without a comma, the built-in
            // converter only accepts defined names (numbers are off).
            if (reader.TokenType == JsonTokenType.String && reader.GetString()!.Contains(',', StringComparison.Ordinal))
            {
                throw new JsonException($"Not a valid {typeof(TEnum).Name}.");
            }

            return _inner.Read(ref reader, typeToConvert, options);
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
            _inner.Write(writer, value, options);
    }
}
