using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests.Import;

/// <summary>Makes the database find a name taken where an import's own comparison didn't (a server without ICU).</summary>
internal static class NameClash
{
    /// <summary>From now on, an insert into the table fails the way this unique index would (none: an unnamed one).</summary>
    public static async Task OnInsertAsync(BudgetDbContext db, string table, string constraint, CancellationToken cancellationToken)
    {
#pragma warning disable EF1003 // the names are the tests' own constants; a function body can't take parameters
        await db.Database.ExecuteSqlRawAsync(
            "CREATE FUNCTION clash_test_names() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            $"RAISE unique_violation USING MESSAGE = 'made-up clash'{(constraint.Length > 0 ? $", CONSTRAINT = '{constraint}'" : "")}; END $$; " +
            $"CREATE TRIGGER clash_test_names BEFORE INSERT ON {table} FOR EACH ROW EXECUTE FUNCTION clash_test_names();",
            cancellationToken);
#pragma warning restore EF1003
    }
}
