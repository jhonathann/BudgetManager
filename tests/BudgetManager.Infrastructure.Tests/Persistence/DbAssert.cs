using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

internal static class DbAssert
{
    public const string CheckViolation = PostgresErrorCodes.CheckViolation;
    public const string UniqueViolation = PostgresErrorCodes.UniqueViolation;
    /// <summary>Raised by ON DELETE RESTRICT foreign keys (all of ours, D17).</summary>
    public const string RestrictViolation = PostgresErrorCodes.RestrictViolation;

    /// <summary>Asserts that saving fails because the database rejected it with the given error and constraint.</summary>
    public static async Task RejectsAsync(DbContext db, string sqlState, string constraint)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(sqlState, postgres.SqlState);
        Assert.Equal(constraint, postgres.ConstraintName);
    }
}
