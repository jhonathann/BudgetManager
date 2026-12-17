namespace BudgetManager.Infrastructure.Persistence;

/// <summary>The database's own collations (created by the migrations).</summary>
internal static class Collations
{
    /// <summary>Upper and lower case are equal, accents are not: "Comida" = "comida", "Educación" ≠ "Educacion".</summary>
    public const string CaseInsensitive = "case_insensitive";
}
