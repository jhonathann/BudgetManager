namespace BudgetManager.Import.Tests;

/// <summary>
/// A made-up family workbook (D12) for January and February 2026, laid out like the real one: two categories, the
/// summary tab consistent with the rest, so the check matches. Tests change a cell to see what the reader makes of it.
/// <list type="bullet">
/// <item>Hogar (opening 100.000): Vivienda › Arriendo, Servicios; Comida › Mercado. 60 % then 50 %.</item>
/// <item>Ahorros (opening -20.000; "AHORRO/INVERSIÓN" in the summaries): Ahorros › Fondo. 40 % then 50 %.</item>
/// <item>January: income 3.000.000 (A, with a prima added by formula) + 2.000.000 (B) + 500.000 (household);
/// Arriendo 1.000.000 on the 1st, Mercado =100000+50000-20000 on the 5th, Fondo 500.000 on the 10th.</item>
/// <item>February: income 3.000.000 (A); Servicios 200.000 on the 3rd.</item>
/// </list>
/// </summary>
internal static class Family
{
    public static readonly string[] MonthNames =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public static readonly Dictionary<string, string> Earners = new() { ["SALARIO A"] = "Ana", ["SALARIO B"] = "Luis" };

    public static TestWorkbook Workbook()
    {
        var book = new TestWorkbook();
        MonthTab(book.Tab("ENERO"), days: 31);
        var january = book.Tab("ENERO");
        january[(Day(1), 5)] = 1_000_000m;
        january[(Day(2), 5)] = new TestWorkbook.Blank(); // formatted, but empty
        january[(Day(5), 7)] = new Formula("100000+50000-20000", 130_000m);
        january[(Day(10), 8)] = 500_000m;
        MonthTab(book.Tab("FEBRERO"), days: 29); // the template's February has a 29th
        book.Tab("FEBRERO")[(Day(3), 6)] = 200_000m;

        var budget = book.Tab("BUDGET");
        budget[("E", 1)] = "Prima";
        budget[("E", 2)] = 500_000m;
        MonthHeader(budget, 4, "C", "CONCEPTO");
        budget[("C", 5)] = "SALARIO A";
        budget[("E", 5)] = new Formula("2500000+E2", 3_000_000m);
        budget[("F", 5)] = 3_000_000m;
        budget[("C", 6)] = "SALARIO B";
        budget[("E", 6)] = 2_000_000m;
        budget[("C", 7)] = "OTROS INGRESOS";
        budget[("E", 7)] = 500_000m;
        budget[("C", 8)] = "TOTAL";
        MonthHeader(budget, 11, "C", "CATEGORÍA");
        budget[("C", 12)] = "HOGAR";
        budget[("E", 12)] = 0.6m;
        budget[("F", 12)] = 0.5m;
        budget[("C", 13)] = "AHORRO/INVERSIÓN";
        budget[("E", 13)] = 0.4m;
        budget[("F", 13)] = 0.5m;

        var summary = book.Tab("PPTO. MES");
        summary[("C", 62)] = "TOTAL DE GASTOS REAL";
        MonthHeader(summary, 63, null, null);
        Categories(summary, 64, (1_130_000m, 200_000m), (500_000m, 0m));
        MonthHeader(summary, 76, "C", "DISTRIBUCIÓN GASTOS");
        summary[("B", 76)] = "Saldos Finales Año Anterior";
        Categories(summary, 77, (0m, 0m), (0m, 0m));
        summary[("B", 77)] = 100_000m;
        summary[("B", 78)] = -20_000m;
        summary[("C", 88)] = "DIFERENCIA VALOR REAL VS OBJETIVO";
        MonthHeader(summary, 89, null, null);
        Categories(summary, 90, (2_270_000m, 3_570_000m), (1_680_000m, 3_180_000m));
        return book;
    }

    /// <summary>The column of a day in a month tab: the 1st is E.</summary>
    public static string Day(int day) => TestWorkbook.Letters(4 + day);

    private static void MonthTab(Dictionary<(string, int), object> tab, int days)
    {
        tab[("B", 3)] = "SALIDAS DE EFECTIVO";
        tab[("A", 4)] = "CATEGORÍA";
        tab[("B", 4)] = "CONCEPTO";
        tab[("C", 4)] = "RUBRO";
        for (var day = 1; day <= days; day++)
        {
            tab[(Day(day), 4)] = 46022m + day; // a template's dates: the reader goes by position
        }

        tab[(Day(days + 1), 4)] = "TOTAL";
        for (var row = 5; row <= 8; row++)
        {
            tab[(Day(days + 1), row)] = new Formula($"SUM(E{row}:{Day(days)}{row})", 1m); // the real sheet fills it: never a day
        }

        (tab[("A", 5)], tab[("B", 5)], tab[("C", 5)]) = ("Hogar", "Vivienda", "Arriendo");
        tab[("C", 6)] = "Servicios";
        (tab[("B", 7)], tab[("C", 7)]) = ("Comida", "Mercado");
        (tab[("A", 8)], tab[("B", 8)], tab[("C", 8)]) = ("Ahorros", "Ahorros", "Fondo");
        tab[("B", 9)] = "TOTAL";
    }

    private static void MonthHeader(Dictionary<(string, int), object> tab, int row, string? labelColumn, string? label)
    {
        if (labelColumn is not null)
        {
            tab[(labelColumn, row)] = label!;
        }

        for (var month = 0; month < 12; month++)
        {
            tab[(TestWorkbook.Letters(5 + month), row)] = MonthNames[month];
        }
    }

    private static void Categories(Dictionary<(string, int), object> tab, int row, (decimal January, decimal February) home, (decimal January, decimal February) savings)
    {
        (tab[("C", row)], tab[("E", row)], tab[("F", row)]) = ("HOGAR", home.January, home.February);
        (tab[("C", row + 1)], tab[("E", row + 1)], tab[("F", row + 1)]) = ("AHORRO/INVERSIÓN", savings.January, savings.February);
    }
}
