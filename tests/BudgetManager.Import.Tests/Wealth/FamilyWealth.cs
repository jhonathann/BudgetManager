using BudgetManager.Domain.Accounts;
using BudgetManager.Import.Wealth;

namespace BudgetManager.Import.Tests.Wealth;

/// <summary>
/// The made-up wealth workbooks (D12), laid out like the real ones. Tests change a cell to see what the reader makes of it.
/// <list type="bullet">
/// <item>Investments, "Fondo A": 1.000.000 put in on 2025-01-01; on 2025-07-01 worth 1.050.000, then 200.000 put in the
/// same day (two rows); 1.300.000 on 2026-01-01.</item>
/// <item>The budget's net-worth tab, for 2026: CUENTA A (January 500.000, February 0), CASA (300.000.000 in January and
/// February), and a "FONDOS" row that repeats the investments.</item>
/// </list>
/// </summary>
internal static class FamilyWealth
{
    public const int Year = 2026;

    public static AccountMap Map() => new(
        [new TabAccount("Fondo A", AccountKind.Investment, Name: null, "Banco Uno", "Ana")],
        [
            new RowAccount("CUENTA A", AccountKind.Bank, "Cuenta", Institution: null, Owner: null, HeldSince: null),
            new RowAccount("casa", AccountKind.Asset, "Casa", Institution: null, Owner: null, new DateOnly(2025, 1, 1)),
        ]);

    public static TestWorkbook Investments()
    {
        var book = new TestWorkbook();
        var summary = book.Tab("Summary");
        summary[("A", 3)] = "Tab Name";
        summary[("F", 3)] = "XIRR";
        summary[("A", 5)] = "TOTAL";
        summary[("F", 5)] = 0.12m;
        AccountTab(book, "Fondo A");
        return book;
    }

    /// <summary>An account's tab: the template's figures above, its table from row 21, and what the template keeps below.</summary>
    public static Dictionary<(string Column, int Row), object> AccountTab(TestWorkbook book, string name)
    {
        var tab = book.Tab(name);
        (tab[("B", 3)], tab[("C", 3)]) = ("Total Invested:", 1_200_000m);
        (tab[("B", 4)], tab[("C", 4)]) = ("Total Value:", 1_300_000m);
        (tab[("H", 3)], tab[("I", 3)]) = ("Annualized Return:", 0.091m);
        (tab[("A", 21)], tab[("B", 21)], tab[("C", 21)]) = ("Date", "Amount Invested", "Total Value");
        Row(tab, 22, new DateOnly(2025, 1, 1), 1_000_000m, 1_000_000m);
        Row(tab, 23, new DateOnly(2025, 7, 1), 0m, 1_050_000m);
        Row(tab, 24, new DateOnly(2025, 7, 1), 200_000m, 1_250_000m);
        Row(tab, 25, new DateOnly(2026, 1, 1), 0m, 1_300_000m);
        tab[("A", 26)] = new TestWorkbook.Blank();
        tab[("D", 26)] = " - ";
        tab[("C", 27)] = "Insert new rows above this one, then copy formulas down";
        tab[("A", 28)] = Serial(new DateOnly(2026, 1, 1));
        tab[("B", 28)] = -1_300_000m;
        tab[("C", 28)] = "◄ Used for the XIRR formulas";
        return tab;
    }

    public static void Row(Dictionary<(string Column, int Row), object> tab, int row, DateOnly on, decimal amount, decimal value) =>
        (tab[("A", row)], tab[("B", row)], tab[("C", row)]) = (Serial(on), amount, value);

    /// <summary>A date as a spreadsheet keeps it: a number of days.</summary>
    public static decimal Serial(DateOnly on) => (decimal)on.ToDateTime(TimeOnly.MinValue).ToOADate();

    public static TestWorkbook Budget()
    {
        var book = new TestWorkbook();
        var tab = book.Tab("BALANCE PERSONAL ");
        (tab[("A", 1)], tab[("B", 1)]) = ("BALANCE PERSONAL", "BALANCE PERSONAL");
        for (var month = 1; month <= 12; month++)
        {
            tab[(TestWorkbook.Letters(month + 1), 2)] = Family.MonthNames[month - 1];
        }

        (tab[("A", 4)], tab[("B", 4)], tab[("C", 4)], tab[("D", 4)]) = ("CUENTA A", 500_000m, 0m, new TestWorkbook.Blank());
        (tab[("A", 5)], tab[("B", 5)]) = ("FONDOS", 1_300_000m);
        (tab[("A", 6)], tab[("B", 6)]) = ("Subtotal", 1_800_000m);
        (tab[("A", 8)], tab[("B", 8)], tab[("C", 8)]) = ("CASA", 300_000_000m, 300_000_000m);
        tab[("A", 9)] = "CASA"; // the same label on a row with no values
        return book;
    }
}
