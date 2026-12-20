using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Testing;

/// <summary>
/// A made-up import file (#27, D12): Hogar (Comida › Mercado, Frutas; Casa › Arriendo) and Ahorros (Fondo › Cuenta, and
/// Metas, an empty concept), January and February 2026, Ana and Luis earning.
/// </summary>
public static class ImportSamples
{
    public static ImportRequest Valid() => new(
        new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1),
        [
            new ImportCategoryRequest("Hogar", 150_000.5m, [new("Comida", ["Mercado", "Frutas"]), new("Casa", ["Arriendo"])]),
            new ImportCategoryRequest("Ahorros", 0m, [new("Fondo", ["Cuenta"]), new("Metas", [])]),
        ],
        [
            new ImportIncomeRequest("Ana", IncomeKind.Salary, new DateOnly(2026, 1, 1), 3_000_000m),
            new ImportIncomeRequest("Luis", IncomeKind.Salary, new DateOnly(2026, 2, 1), 2_000_000m),
            new ImportIncomeRequest(null, IncomeKind.Other, new DateOnly(2026, 2, 1), 100_000m),
            new ImportIncomeRequest("Ana", IncomeKind.Bonus, new DateOnly(2026, 2, 1), 400_000m),
        ],
        [
            new ImportAllocationRequest(new DateOnly(2026, 1, 1), "Hogar", 0.8m),
            new ImportAllocationRequest(new DateOnly(2026, 1, 1), "Ahorros", 0.2m),
            new ImportAllocationRequest(new DateOnly(2026, 2, 1), "Hogar", 0.75m),
            new ImportAllocationRequest(new DateOnly(2026, 2, 1), "Ahorros", 0.25m),
        ],
        [
            new ImportMovementRequest("Hogar", "Comida", "Mercado", new DateOnly(2026, 1, 5), 85_000m),
            new ImportMovementRequest("hogar", "comida", "FRUTAS", new DateOnly(2026, 2, 28), 12_500.5m),
            new ImportMovementRequest("Hogar", "Casa", "Arriendo", new DateOnly(2026, 1, 31), -1_000m),
            new ImportMovementRequest("Ahorros", "Fondo", "Cuenta", new DateOnly(2026, 1, 1), 50m),
        ]);
}
