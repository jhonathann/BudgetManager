using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Wealth;

/// <summary>
/// The budget workbook's net-worth tab (#182): a row per thing the family has, labelled in column A, and a column per
/// month. A month's value is noted on its 1st (the sheet has no day; its investments' values are the ones their tabs
/// have at the month's start). An empty cell notes nothing; a 0 does.
/// </summary>
public sealed class BalanceTab
{
    public const string Name = "BALANCE PERSONAL";

    private static readonly string[] Totals = ["Subtotal", "TOTAL ACTIVOS", "TOTAL PASIVOS", "PATRIMONIO", "VARIACION"];

    private readonly Sheet _tab;
    private readonly int _year;
    private readonly Dictionary<int, string> _months;
    private readonly List<int> _rows; // those with a value, below the months' names

    private BalanceTab(Sheet tab, int year, int header)
    {
        (_tab, _year, _months) = (tab, year, Labels.MonthColumns(tab, header));
        _rows = [.. tab.Rows.Where(r => r > header && _months.Values.Any(c => !tab.IsBlank(c, r)))];
    }

    /// <summary>The tab, for the year its columns are; null, and an error, when the workbook has none like it.</summary>
    public static BalanceTab? Find(Workbook workbook, int year, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(findings);
        if (workbook[Name] is { } tab && tab.Rows.FirstOrDefault(r => Labels.MonthColumns(tab, r).Count == 12) is > 0 and var header)
        {
            return new BalanceTab(tab, year, header);
        }

        findings.Add(new Finding(true, Name, "The budget workbook has no tab with this name and a column per month."));
        return null;
    }

    /// <summary>A note per row with values that isn't one of these, the tab's own totals aside.</summary>
    public IEnumerable<Finding> LeftOut(IEnumerable<string?> read) =>
        _rows.Select(r => (Row: r, Label: _tab.Text("A", r))).Where(r => !Totals.Concat(read).Any(l => Labels.Same(l, r.Label)))
            .Select(r => new Finding(false, $"{Name}!A{r.Row}", r.Label is null ? "A row with values and no label: left out." : $"\"{r.Label}\" isn't in the accounts file: left out."));

    /// <summary>
    /// A row's records, oldest first; the first value is also noted on <paramref name="heldSince"/>, when given. What
    /// couldn't be read is an error in <paramref name="findings"/>.
    /// </summary>
    public IReadOnlyList<AccountRecord> Read(string label, DateOnly? heldSince, TimeProvider time, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var rows = _rows.Where(r => Labels.Same(_tab.Text("A", r), label)).ToList(); // a label may repeat on empty rows
        if (rows is not [var row])
        {
            findings.Add(new Finding(true, Name, $"{rows.Count} rows named \"{label}\" have values: expected one."));
            return [];
        }

        var records = new List<AccountRecord>();
        foreach (var (month, column) in _months.OrderBy(m => m.Key).Where(m => !_tab.IsBlank(m.Value, row)))
        {
            var where = $"{Name}!{column}{row}";
            if (Cells.Number(_tab[column, row], where, findings) is { } value)
            {
                var record = new AccountRecord(new DateOnly(_year, month, 1), Cells.Cents(value, where, findings), 0m);
                if (Finding.Passes(() => Dates.ValidUntilToday(record.On, time, "date"), where, findings)
                    && Finding.Passes(() => AccountRules.ValueBefore(record.ValueBefore, "value"), where, findings))
                {
                    records.Add(record);
                }
            }
        }

        if (heldSince is { } since && records is [var first, ..]
            && Finding.Passes(() => Dates.ValidUntilToday(since, time, "heldSince"), $"\"{label}\" heldSince", findings))
        {
            if (since >= first.On)
            {
                findings.Add(new Finding(true, $"\"{label}\" heldSince", $"It must be before its first value ({first.On:yyyy-MM-dd})."));
                return records;
            }

            records.Insert(0, first with { On = since });
        }

        return records;
    }
}
