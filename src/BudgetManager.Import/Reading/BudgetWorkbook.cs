using System.Globalization;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Reading;

/// <summary>Something the reader noticed: an error stops the import file from being written; a note is for reading.</summary>
public sealed record Finding(bool IsError, string Where, string What);

/// <summary>
/// What the reader made of the workbook: the import request (null when there were errors), its findings, the summary
/// tab's figures and the months read, for the check (<see cref="Check"/>).
/// </summary>
public sealed record ReadResult(ImportRequest? Request, IReadOnlyList<Finding> Findings, SummaryTab Summary, IReadOnlyList<DateOnly> Months);

/// <summary>
/// The family's yearly budget workbook (#27, D30), read as the app's data:
/// <list type="bullet">
/// <item>Month tabs (ENERO … DICIEMBRE), read by <see cref="MonthTab"/>: the tree, and one movement per amount
/// (<see cref="CellAmounts"/>), on the day of its column. Every month's tree must be ENERO's (names compared as the app
/// does, <see cref="TreeNames"/>), and its movements take ENERO's spelling.</item>
/// <item>BUDGET: income per month (columns by month name), one row per earner ("SALARIO A", mapped to a member) and
/// "OTROS INGRESOS" for the household, dated the 1st (the sheet has no day); then each category's share.</item>
/// <item>PPTO. MES: each category's opening balance (<see cref="SummaryTab"/>), and the sheet's own totals for the check.</item>
/// </list>
/// The app's rules decide what is an error (names, amounts, shares: their own messages); amounts beyond the cent are
/// rounded as the app rounds money (half a cent up) and noted. Months after <c>last</c> are left out.
/// </summary>
public static class BudgetWorkbook
{
    private static readonly string[] MonthTabs =
        ["ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO", "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE"];

    /// <summary>Reads January to <paramref name="last"/> (a month's first day) of its year.</summary>
    /// <param name="workbook">The workbook.</param>
    /// <param name="last">The last month to import.</param>
    /// <param name="earners">The BUDGET tab's earner rows ("SALARIO A") and the member each is in the app.</param>
    public static ReadResult Read(Workbook workbook, DateOnly last, IReadOnlyDictionary<string, string> earners)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(earners);
        var findings = new List<Finding>();
        var first = new DateOnly(last.Year, 1, 1);
        var months = Enumerable.Range(0, last.Month).Select(first.AddMonths).ToList();

        var januaryTab = Tab(workbook, MonthTabs[0], findings);
        var january = januaryTab is null ? null : MonthTab.Read(januaryTab, findings);
        if (januaryTab is not null && january is null)
        {
            findings.Add(new Finding(true, januaryTab.Name, MonthTab.NoHeader));
        }

        var movements = new List<ImportMovementRequest>();
        foreach (var month in months)
        {
            if (january is not null && Tab(workbook, MonthTabs[month.Month - 1], findings) is { } tab)
            {
                movements.AddRange(ReadMovements(tab, month, january, findings));
            }
        }

        var tree = january?.Tree ?? [];
        var categories = tree.Select(c => c.Name).ToList();
        var budget = Tab(workbook, "BUDGET", findings);
        var income = budget is null ? [] : ReadIncome(budget, months, earners, findings);
        var allocations = budget is null ? [] : ReadShares(budget, months, categories, findings);
        var summaryTab = Tab(workbook, "PPTO. MES", findings);
        var summary = summaryTab is null ? SummaryTab.Empty : SummaryTab.Read(summaryTab, months, categories, findings);

        var request = new ImportRequest(first, last,
            [
                .. tree.Select(c => new ImportCategoryRequest(c.Name, Opening(summary, c.Name, findings),
                    [.. c.Concepts.Select(n => new ImportConceptRequest(n.Name, n.Rubros))])),
            ],
            income, allocations, movements);
        return new ReadResult(findings.Exists(f => f.IsError) ? null : request, findings, summary, months);
    }

    private static Sheet? Tab(Workbook workbook, string name, List<Finding> findings)
    {
        var tab = workbook[name];
        if (tab is null)
        {
            findings.Add(new Finding(true, name, "The workbook has no tab with this name."));
        }

        return tab;
    }

    // ---- Movements (month tabs)

    private static IEnumerable<ImportMovementRequest> ReadMovements(Sheet tab, DateOnly month, MonthTab january, List<Finding> findings)
    {
        var read = MonthTab.Read(tab, []); // its names' findings: ENERO's are reported once, and any difference is an error below
        if (read is null)
        {
            findings.Add(new Finding(true, tab.Name, MonthTab.NoHeader));
            yield break;
        }

        if (!read.SameTree(january))
        {
            findings.Add(new Finding(true, tab.Name, "Its tree isn't the same as ENERO's (the rows must match, names as the app compares them)."));
            yield break;
        }

        foreach (var stray in read.AmountsWithoutRubro)
        {
            findings.Add(new Finding(true, stray, "An amount on a row with no rubro: nothing to file it under."));
        }

        foreach (var (place, named) in read.Places.Zip(january.Places))
        {
            foreach (var column in tab.Columns(place.Row).Where(read.IsDay))
            {
                var day = MonthTab.Day(column);
                var where = $"{tab.Name}!{column}{place.Row}";
                var amounts = CellAmounts.Of(tab[column, place.Row]);
                if (amounts.Unreadable)
                {
                    findings.Add(new Finding(true, where, Cells.NotANumber));
                    continue;
                }

                if (amounts.Values.Count == 0)
                {
                    continue;
                }

                if (day > DateTime.DaysInMonth(month.Year, month.Month))
                {
                    findings.Add(new Finding(true, where, $"An amount on day {day}, which {month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} doesn't have."));
                    continue;
                }

                if (amounts.KeptWhole)
                {
                    findings.Add(new Finding(false, where, "A formula that isn't a plain sum: its result was kept as one movement."));
                }

                foreach (var amount in amounts.Values)
                {
                    var cents = Cents(amount, where, findings);
                    if (Valid(() => MovementAmounts.Valid(cents, "amount"), where, findings))
                    {
                        yield return new ImportMovementRequest(named.Category, named.Concept, named.Rubro, month.AddDays(day - 1), cents);
                    }
                }
            }
        }
    }

    // ---- Income and shares (BUDGET)

    private static List<ImportIncomeRequest> ReadIncome(Sheet tab, List<DateOnly> months, IReadOnlyDictionary<string, string> earners, List<Finding> findings)
    {
        var header = Labels.Row(tab, "C", "CONCEPTO");
        var columns = header == 0 ? [] : Labels.MonthColumns(tab, header);
        if (!months.TrueForAll(m => columns.ContainsKey(m.Month)))
        {
            findings.Add(new Finding(true, tab.Name, "No income table (\"CONCEPTO\" in column C, then a column per month, by name)."));
            return [];
        }

        var income = new List<ImportIncomeRequest>();
        foreach (var row in tab.Rows.Where(r => r > header))
        {
            var label = tab.Text("C", row);
            if (Labels.Same(label, "TOTAL"))
            {
                break;
            }

            if (label is null)
            {
                // a blank row between earners: nothing to read, unless it has amounts with no one to give them to
                foreach (var month in months.Where(m => Cells.Number(tab[columns[m.Month], row], $"{tab.Name}!{columns[m.Month]}{row}", findings) is not (null or 0)))
                {
                    findings.Add(new Finding(true, $"{tab.Name}!{columns[month.Month]}{row}", "An income with no label in column C: no one to give it to."));
                }

                continue;
            }

            var household = Labels.Same(label, "OTROS INGRESOS");
            var matching = earners.Where(e => Labels.Same(e.Key, label)).Select(e => e.Value).ToList();
            if (!household && matching.Count > 1)
            {
                findings.Add(new Finding(true, $"{tab.Name}!C{row}", $"\"{label}\" matches more than one --earner: give it one."));
                continue;
            }

            var earner = matching.FirstOrDefault();
            if (!household && earner is null)
            {
                findings.Add(new Finding(true, $"{tab.Name}!C{row}", $"\"{label}\": no member given for it (--earner \"{label}=<member>\")."));
                continue;
            }

            foreach (var month in months)
            {
                var where = $"{tab.Name}!{columns[month.Month]}{row}";
                var cell = tab[columns[month.Month], row];
                if (Cells.Number(cell, where, findings) is not { } value || value == 0)
                {
                    continue;
                }

                var cents = Cents(value, where, findings);
                if (!Valid(() => IncomeAmounts.Valid(cents, "amount"), where, findings))
                {
                    continue;
                }

                if (cell!.Formula is { } formula && (!CellAmounts.IsPlainSum(formula) || CellAmounts.Of(cell).Values.Count > 1)) // a cell with a value is there
                {
                    findings.Add(new Finding(false, where, "A formula (e.g. with a prima or vacation pay): imported as one entry with its total."));
                }

                income.Add(new ImportIncomeRequest(earner, household ? IncomeKind.Other : IncomeKind.Salary, month, cents));
            }
        }

        return income;
    }

    private static List<ImportAllocationRequest> ReadShares(Sheet tab, List<DateOnly> months, List<string> categories, List<Finding> findings)
    {
        var header = Labels.Row(tab, "C", "CATEGORÍA");
        var columns = header == 0 ? [] : Labels.MonthColumns(tab, header);
        var rows = header == 0 ? [] : Labels.CategoryRows(tab, header, categories, findings);
        if (!months.TrueForAll(m => columns.ContainsKey(m.Month)) || rows.Count == 0)
        {
            findings.Add(new Finding(true, tab.Name, "No shares table (\"CATEGORÍA\" in column C, then a row per category)."));
            return [];
        }

        var shares = new List<ImportAllocationRequest>();
        foreach (var month in months)
        {
            var monthShares = new List<decimal>();
            foreach (var (category, row) in rows)
            {
                var where = $"{tab.Name}!{columns[month.Month]}{row}";
                if (Cells.Number(tab[columns[month.Month], row], where, findings) is not { } read)
                {
                    continue;
                }

                var share = decimal.Round(read, 10); // a float's noise, e.g. 0.35000000000000003
                if (Valid(() => AllocationShares.Valid(share, "share"), where, findings))
                {
                    monthShares.Add(share);
                    shares.Add(new ImportAllocationRequest(month, category, share));
                }
            }

            if (!AllocationShares.AddUpToWhole(monthShares))
            {
                findings.Add(new Finding(false, $"{tab.Name} {Labels.MonthName(month.Month)}",
                    $"The shares add up to {(monthShares.Sum() * 100).ToString("0.##", CultureInfo.InvariantCulture)} %, not 100 % (imported as they are)."));
            }
        }

        return shares;
    }

    // ---- Opening balances (PPTO. MES)

    private static decimal Opening(SummaryTab summary, string category, List<Finding> findings)
    {
        var where = $"PPTO. MES, opening balance of {category}";
        var cents = Cents(summary.OpeningBalances.GetValueOrDefault(category), where, findings);
        return Valid(() => Amounts.Valid(cents, "openingBalance"), where, findings) ? cents : 0;
    }

    // ---- Values and the app's rules

    /// <summary>An amount to the cent, as the app rounds money (half a cent up); a change is noted.</summary>
    private static decimal Cents(decimal value, string where, List<Finding> findings)
    {
        var cents = decimal.Round(value, 2, MidpointRounding.AwayFromZero);
        if (cents != value)
        {
            findings.Add(new Finding(false, where, $"Rounded to the cent: {Cells.Amount(cents)}."));
        }

        return cents;
    }

    /// <summary>Whether a value passes one of the app's rules; when not, an error with the rule's own message.</summary>
    private static bool Valid(Func<decimal> rule, string where, List<Finding> findings)
    {
        try
        {
            rule();
            return true;
        }
        catch (InvalidValueException refused)
        {
            findings.Add(new Finding(true, where, refused.Message));
            return false;
        }
    }
}
