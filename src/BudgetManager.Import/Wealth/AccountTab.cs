using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Wealth;

/// <summary>What an account's tab says it earned, for the check; null where the cell has no number (<see cref="At"/>).</summary>
public sealed record SheetFigures(decimal? PutIn, decimal? Value, decimal? Xirr)
{
    /// <summary>A figure the sheet calculated; null when its cell is empty, isn't a number, or wasn't saved.</summary>
    public static decimal? At(Sheet tab, string column, int row)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return tab.IsBlank(column, row) ? null : CellAmounts.Value(tab[column, row]);
    }
}

/// <summary>
/// An account's tab in the investments workbook (#182): a table of dates, what was put in (− taken out) and the value
/// once it was in, down to the template's "Insert new rows above" line. A date's rows (the value, then the
/// contribution) are one record (<see cref="Merged"/>).
/// </summary>
public sealed record AccountTab(IReadOnlyList<AccountRecord> Records, SheetFigures Sheet)
{
    private const string End = "Insert new rows above";

    /// <summary>In C, on the template's own row below the table (the XIRR's last flow).</summary>
    private const string Closing = "Used for the XIRR";

    /// <summary>A row of the table: a value on a date, once <see cref="Amount"/> was in.</summary>
    private sealed record TableRow(int Row, DateOnly On, decimal Amount, decimal Value);

    /// <summary>Whether a tab is an account's: it has the table.</summary>
    public static bool IsOne(Sheet tab) => Header(tab) > 0;

    /// <summary>The tab's records, oldest first; what couldn't be read is an error in <paramref name="findings"/>.</summary>
    public static AccountTab Read(Sheet tab, TimeProvider time, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(findings);
        var figures = new SheetFigures(SheetFigures.At(tab, "C", 3), SheetFigures.At(tab, "C", 4), SheetFigures.At(tab, "I", 3)); // the template's places
        var header = Header(tab);
        var end = tab.Rows.FirstOrDefault(r => r > header && tab.Text("C", r)?.StartsWith(End, StringComparison.OrdinalIgnoreCase) == true);
        if (header == 0 || end == 0)
        {
            findings.Add(new Finding(true, tab.Name, $"Not an account's tab: no table with Date, Amount Invested and Total Value, down to \"{End}…\"."));
            return new AccountTab([], figures);
        }

        // Anything there but the template's own row was typed in the wrong place, whether or not it could be read.
        findings.AddRange(tab.Rows.Where(r => r > end && !(tab.IsBlank("B", r) && tab.IsBlank("C", r))
                && tab.Text("C", r)?.Contains(Closing, StringComparison.OrdinalIgnoreCase) != true)
            .Select(r => new Finding(true, $"{tab.Name}!A{r}", $"A record below \"{End}…\": move it above that line.")));

        var days = ReadRows(tab, header, end, time, findings).GroupBy(r => r.On).Select(g => g.ToList()).ToList();
        if (days.Count == 0)
        {
            findings.Add(new Finding(true, tab.Name, "No records."));
        }

        var records = days.Select(d => (Day: d, Record: Merged(d))).ToList();
        if (records.Count(r => r.Record.ValueAfter != r.Day[^1].Value || r.Record.Contribution != r.Day.Sum(x => x.Amount)) is > 0 and var rounded)
        {
            findings.Add(new Finding(false, tab.Name, $"{rounded} records rounded to the cent."));
        }

        if (days.Count(d => d.Count > 1) is > 0 and var merged)
        {
            findings.Add(new Finding(false, tab.Name, $"{merged} days with several rows, each read as one record."));
        }

        return new AccountTab([.. records.Where(r => FollowsTheRules(r.Record, $"{tab.Name}!C{r.Day[^1].Row}", findings)).Select(r => r.Record)], figures);
    }

    /// <summary>
    /// A day's rows as one record: the contribution is their sum, and the value before it what the last row says less
    /// that. So the value after is the sheet's, to the cent.
    /// </summary>
    private static AccountRecord Merged(List<TableRow> day)
    {
        var contribution = Cells.ToCents(day.Sum(r => r.Amount));
        return new AccountRecord(day[0].On, Cells.ToCents(day[^1].Value) - contribution, contribution);
    }

    private static bool FollowsTheRules(AccountRecord record, string where, List<Finding> findings)
    {
        if (record.ValueAfter >= 0m && !AccountRules.IsValueBefore(record.ValueBefore))
        {
            findings.Add(new Finding(true, where, $"Worth less than what was put in that day: the value before it would be {Cells.Amount(record.ValueBefore)}."));
            return false;
        }

        return Finding.Passes(() => AccountRules.ValueBefore(record.ValueBefore, "value"), where, findings)
            && Finding.Passes(() => AccountRules.Contribution(record.Contribution, record.ValueBefore, followed: true, "contribution"), where, findings);
    }

    /// <summary>The table's rows with anything in them, in their order, which must be the dates'.</summary>
    private static List<TableRow> ReadRows(Sheet tab, int header, int end, TimeProvider time, List<Finding> findings)
    {
        var rows = new List<TableRow>();
        foreach (var row in tab.Rows.Where(r => r > header && r < end && !(tab.IsBlank("A", r) && tab.IsBlank("B", r) && tab.IsBlank("C", r))))
        {
            if (ReadRow(tab, row, time, findings) is not { } read)
            {
                continue;
            }

            if (rows.Count > 0 && read.On < rows[^1].On)
            {
                findings.Add(new Finding(true, $"{tab.Name}!A{row}", $"{read.On:yyyy-MM-dd} comes after {rows[^1].On:yyyy-MM-dd}: the dates must be in order."));
            }

            rows.Add(read);
        }

        return rows;
    }

    private static TableRow? ReadRow(Sheet tab, int row, TimeProvider time, List<Finding> findings)
    {
        var on = Date(tab["A", row], $"{tab.Name}!A{row}", time, findings);
        var amount = Number(tab, "B", row, findings);
        if (tab.IsBlank("C", row))
        {
            findings.Add(new Finding(true, $"{tab.Name}!C{row}", "A row with no value."));
            return null;
        }

        return Number(tab, "C", row, findings) is { } value && on is { } day && amount is { } put ? new TableRow(row, day, put, value) : null;
    }

    /// <summary>A cell's number, of a size the app keeps (so adding them up can't overflow); its cents are rounded later.</summary>
    private static decimal? Number(Sheet tab, string column, int row, List<Finding> findings)
    {
        var where = $"{tab.Name}!{column}{row}";
        return Cells.Number(tab[column, row], where, findings) is { } number && Finding.Passes(() => Amounts.Valid(Cells.ToCents(number), "amount"), where, findings)
            ? number
            : null;
    }

    /// <summary>A date cell's day: a spreadsheet keeps it as a number of days.</summary>
    private static DateOnly? Date(Cell? cell, string where, TimeProvider time, List<Finding> findings)
    {
        if (CellAmounts.Value(cell) is not (>= 1m and < 2_958_466m and var serial)) // to 9999-12-31, the last a spreadsheet has
        {
            findings.Add(new Finding(true, where, "Not a date."));
            return null;
        }

        var on = DateOnly.FromDateTime(DateTime.FromOADate((double)decimal.Floor(serial)));
        return Finding.Passes(() => Dates.ValidUntilToday(on, time, "date"), where, findings) ? on : null;
    }

    private static int Header(Sheet tab) => tab.Rows.FirstOrDefault(r =>
        Labels.Same(tab.Text("A", r), "Date") && Labels.Same(tab.Text("B", r), "Amount Invested") && Labels.Same(tab.Text("C", r), "Total Value"));
}
