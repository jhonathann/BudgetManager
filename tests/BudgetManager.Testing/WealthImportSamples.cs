using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;

namespace BudgetManager.Testing;

/// <summary>
/// A made-up wealth import file (#182, D12): Fondo A at Banco Uno (Ana's, followed; its records not in date order), and
/// Casa (the family's, just its value).
/// </summary>
public static class WealthImportSamples
{
    public static WealthImportRequest Valid() => new(
        [
            new ImportAccountRequest("Fondo A", AccountKind.Investment, "Banco Uno", "Ana", FollowsReturn: true,
                [
                    new ImportAccountRecordRequest(new DateOnly(2025, 1, 1), 0m, 1_000_000m),
                    new ImportAccountRecordRequest(new DateOnly(2026, 1, 1), 1_100_000m, 0m),
                    new ImportAccountRecordRequest(new DateOnly(2025, 7, 1), 1_050_000.5m, -50_000.5m),
                ]),
            new ImportAccountRequest("Casa", AccountKind.Asset, Institution: null, Owner: null, FollowsReturn: false,
                [new ImportAccountRecordRequest(new DateOnly(2026, 1, 1), 300_000_000m, 0m)]),
        ]);
}
