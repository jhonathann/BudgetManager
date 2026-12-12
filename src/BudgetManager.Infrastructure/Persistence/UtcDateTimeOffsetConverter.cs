using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>Stores every <see cref="DateTimeOffset"/> as UTC, the only offset PostgreSQL timestamptz accepts.</summary>
public sealed class UtcDateTimeOffsetConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(
    value => value.ToUniversalTime(),
    value => value);
