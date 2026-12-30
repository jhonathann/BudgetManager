using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Wealth;

/// <summary>What the reader made of the workbooks: the import request (null when there were errors), its findings, and the followed accounts' figures.</summary>
public sealed record WealthReadResult(WealthImportRequest? Request, IReadOnlyList<Finding> Findings, WealthCheck Check);

/// <summary>
/// The wealth history (#182, D35): the investments workbook's account tabs (<see cref="AccountTab"/>) and the budget
/// workbook's net-worth tab (<see cref="BalanceTab"/>), as the accounts the map says they are (<see cref="AccountMap"/>).
/// The app's own rules decide what is an error; a tab, or a row with values, that isn't in the map is noted. The budget
/// workbook's savings tab isn't read: it repeats the account tabs' values.
/// </summary>
public static class WealthWorkbooks
{
    /// <param name="investments">The investments workbook.</param>
    /// <param name="budget">The budget workbook, for its net-worth tab.</param>
    /// <param name="year">The year of the net-worth tab's months.</param>
    /// <param name="map">Which account each tab and row is.</param>
    /// <param name="time">For the dates' rule: nothing after today.</param>
    public static WealthReadResult Read(Workbook investments, Workbook budget, int year, AccountMap map, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(investments);
        ArgumentNullException.ThrowIfNull(map);
        var findings = new List<Finding>();
        var followed = ReadTabs(investments, map, time, findings);
        var balance = BalanceTab.Find(budget, year, findings);
        List<ImportAccountRequest> accounts = [.. followed.Select(f => f.Account), .. ReadRows(balance, map, time, findings)];

        findings.AddRange(map.Repeated());
        findings.AddRange(investments.Sheets.Where(s => s.Name != WealthCheck.Summary && !(map.Tabs ?? []).Any(t => t?.Tab?.Trim() == s.Name))
            .Select(s => new Finding(false, s.Name, $"{(AccountTab.IsOne(s) ? "An account's tab" : "A tab without an account's table")} that isn't in the accounts file: left out.")));
        findings.AddRange(balance?.LeftOut((map.Rows ?? []).Select(r => r?.Row)) ?? []);
        findings.AddRange(accounts.GroupBy(a => (a.Name!.ToUpperInvariant(), a.Institution?.ToUpperInvariant())).Where(g => g.Count() > 1)
            .Select(g => new Finding(true, g.First().Name!, "Two accounts of one institution have this name.")));
        if (accounts.Count == 0)
        {
            findings.Add(new Finding(true, "accounts file", "No accounts to import."));
        }

        return new WealthReadResult(
            findings.Exists(f => f.IsError) ? null : new WealthImportRequest(accounts),
            findings,
            WealthCheck.Of([.. followed.Select(f => (f.Account.Name!, f.Tab))], investments));
    }

    private static List<(ImportAccountRequest Account, AccountTab Tab)> ReadTabs(Workbook investments, AccountMap map, TimeProvider time, List<Finding> findings)
    {
        var read = new List<(ImportAccountRequest, AccountTab)>();
        foreach (var (entry, i) in (map.Tabs ?? []).Select((t, i) => (t, i)))
        {
            if (entry is not { Tab: { } name, Kind: { } kind })
            {
                findings.Add(new Finding(true, $"tabs[{i}]", "It needs a tab and a kind."));
            }
            else if (investments[name.Trim()] is not { } sheet)
            {
                findings.Add(new Finding(true, name, "The investments workbook has no tab with this name."));
            }
            else
            {
                var tab = AccountTab.Read(sheet, time, findings);
                read.Add((Account(entry.Name ?? name, kind, entry.Institution, entry.Owner, followsReturn: true, tab.Records, $"tabs[{i}]", findings), tab));
            }
        }

        return read;
    }

    private static List<ImportAccountRequest> ReadRows(BalanceTab? balance, AccountMap map, TimeProvider time, List<Finding> findings)
    {
        var read = new List<ImportAccountRequest>();
        foreach (var (entry, i) in (map.Rows ?? []).Select((r, i) => (r, i)))
        {
            if (entry is not { Row: { } label, Kind: { } kind })
            {
                findings.Add(new Finding(true, $"rows[{i}]", "It needs a row and a kind."));
            }
            else if (balance is not null)
            {
                var records = balance.Read(label, entry.HeldSince, time, findings);
                read.Add(Account(entry.Name ?? label, kind, entry.Institution, entry.Owner, followsReturn: false, records, $"rows[{i}]", findings));
            }
        }

        return read;
    }

    /// <summary>The account as the app keeps it: each setting as its rule returns it, or an error at <paramref name="where"/>.</summary>
    private static ImportAccountRequest Account(
        string name, AccountKind kind, string? institution, string? owner, bool followsReturn, IReadOnlyList<AccountRecord> records, string where,
        List<Finding> findings)
    {
        Finding.Passes(() => AccountRules.FollowsReturn(followsReturn, kind, "kind"), where, findings);
        return new ImportAccountRequest(
            Kept(name, n => Names.Valid(n, "name", "name for an account"), where, findings), kind,
            Kept(institution, i => AccountRules.Institution(i, "institution"), where, findings),
            Kept(owner, o => o is null ? null : Names.Valid(o, "owner", "member name"), where, findings),
            followsReturn, [.. records.Select(r => new ImportAccountRecordRequest(r.On, r.ValueBefore, r.Contribution))]);
    }

    /// <summary>A setting as its rule keeps it (spaces tidied, say); as it was, with an error, when the rule refuses it.</summary>
    private static string? Kept(string? setting, Func<string?, string?> rule, string where, List<Finding> findings) =>
        Finding.Passes(() => rule(setting), where, findings) ? rule(setting) : setting;
}
