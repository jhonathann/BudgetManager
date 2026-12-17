using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>
/// Enums are stored as snake_case text (e.g. <c>AccountKind.CreditCard</c> → <c>credit_card</c>),
/// with a check constraint listing the allowed values. The database stays readable and rejects
/// invalid values even from raw SQL.
/// </summary>
public static class EnumColumns
{
    /// <summary>
    /// The one snake_case rule, shared with the wire format (ContractJson uses the same policy), so a value has
    /// the same name in the database and in the API, acronyms included (<c>CDT</c> → <c>cdt</c>).
    /// </summary>
    public static string ToSnakeCase(string pascalCase)
    {
        ArgumentException.ThrowIfNullOrEmpty(pascalCase);
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(pascalCase);
    }

    public static TEnum Parse<TEnum>(string snakeCase)
        where TEnum : struct, Enum =>
        TryParse(snakeCase, out TEnum value)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(snakeCase), snakeCase, $"Not a valid {typeof(TEnum).Name}.");

    /// <summary>The enum value with this snake_case name (exact match), if there is one.</summary>
    public static bool TryParse<TEnum>(string? snakeCase, out TEnum value)
        where TEnum : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (ToSnakeCase(candidate.ToString()) == snakeCase)
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>Maps an optional enum property the same way; NULL stays allowed.</summary>
    public static void IsSnakeCaseEnum<TEntity, TEnum>(
        this EntityTypeBuilder<TEntity> entity,
        System.Linq.Expressions.Expression<Func<TEntity, TEnum?>> property,
        string table,
        string column)
        where TEntity : class
        where TEnum : struct, Enum
    {
        entity.Property(property).HasConversion(new ValueConverter<TEnum, string>(v => ToSnakeCase(v.ToString()), v => Parse<TEnum>(v)));
        entity.ToTable(t => t.HasCheckConstraint($"ck_{table}_{column}", $"{column} IN ({AllowedValues<TEnum>()})"));
    }

    /// <summary>Maps an enum property to a text column holding snake_case values, with a check constraint.</summary>
    public static void IsSnakeCaseEnum<TEntity, TEnum>(
        this EntityTypeBuilder<TEntity> entity,
        System.Linq.Expressions.Expression<Func<TEntity, TEnum>> property,
        string table,
        string column)
        where TEntity : class
        where TEnum : struct, Enum
    {
        entity.Property(property).HasConversion(v => ToSnakeCase(v.ToString()), v => Parse<TEnum>(v));

        entity.ToTable(t => t.HasCheckConstraint($"ck_{table}_{column}", $"{column} IN ({AllowedValues<TEnum>()})"));
    }

    private static string AllowedValues<TEnum>()
        where TEnum : struct, Enum =>
        string.Join(", ", Enum.GetValues<TEnum>().Select(v => $"'{ToSnakeCase(v.ToString())}'"));
}
