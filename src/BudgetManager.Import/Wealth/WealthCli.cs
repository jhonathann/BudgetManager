using System.Globalization;
using BudgetManager.Contracts.Import;
using BudgetManager.Import.Files;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Wealth;

/// <summary>
/// The wealth history's local reader (#182, D35), as <see cref="ImportCli"/> is the budget's: reads the two workbooks,
/// prints what it found and each account's figures next to the sheet's, and writes the import file
/// (<see cref="ImportFileWriter"/>), unless something couldn't be read.
/// </summary>
public static class WealthCli
{
    public const string Command = "wealth";

    public const string Usage = """
        Usage: BudgetManager.Import wealth <investments.xlsx> <budget.xlsx> --year <yyyy> --accounts <file.accounts.json> --out <file.import.json>

          --year      The year of the budget workbook's net-worth tab (BALANCE PERSONAL).
          --accounts  Which account each tab and row is. Its name must end in ".accounts.json"
                      (gitignored: it names the members). E.g.
                      { "tabs": [ { "tab": "Fund 1", "kind": "investment", "institution": "Some Bank", "owner": "Ana" } ],
                        "rows": [ { "row": "HOUSE", "kind": "asset", "name": "Casa", "heldSince": "2020-01-01" } ] }
                      Without a name, the tab's or row's; without an owner, the family's. heldSince notes the row's first
                      value on that day too. Kinds: bank, cash, savings, investment, pension, asset, credit_card, debt.
          --out       Where to write the import file: a new file ending in ".import.json", outside any git repository
                      (it holds real names and amounts).

        Nothing is written to any database: the admin tool applies the file on the server.
        Exit codes: 0 written, 1 refused (something couldn't be read, or the output path), 2 usage.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (Options.Parse(args) is not { } options)
        {
            error.WriteLine(Usage);
            return ExitCodes.UsageError;
        }

        if (ImportFileWriter.Problem(options.Out) is { } problem)
        {
            error.WriteLine(problem);
            return ExitCodes.Refused;
        }

        if (AccountMap.TryRead(options.Accounts, error) is not { } map
            || Workbook.TryOpen(options.Investments, error) is not { } investments
            || Workbook.TryOpen(options.Budget, error) is not { } budget)
        {
            return ExitCodes.Refused;
        }

        var result = WealthWorkbooks.Read(investments, budget, options.Year, map, time);
        Finding.Print(result.Findings, output);
        if (result.Request is { } request)
        {
            PrintCheck(request, result.Check, output);
        }

        return ImportFileWriter.Save(result.Request, options.Out, output, error);
    }

    private static void PrintCheck(WealthImportRequest request, WealthCheck check, TextWriter output)
    {
        foreach (var account in request.Accounts!)
        {
            output.WriteLine($"{account.Name}: {account.Records!.Count} records, {account.Records[0].RecordedOn:yyyy-MM-dd} to {account.Records[^1].RecordedOn:yyyy-MM-dd}.");
        }

        foreach (var line in check.Followed)
        {
            output.WriteLine(
                $"{(line.Matches ? "matches" : "DIFFERS")}  {line.Name}: put in {Amount(line.App.PutIn)} (sheet {Amount(line.Sheet.PutIn)}), " +
                $"value {Amount(line.App.Value)} (sheet {Amount(line.Sheet.Value)}), XIRR {Rate(line.App.Xirr)} (sheet {Rate(line.Sheet.Xirr)})");
        }

        output.WriteLine($"Followed accounts together: XIRR {Rate(check.Together.Xirr)}, their flows pooled (the sheet's average weighted by value: {Rate(check.SheetTogether)}).");
    }

    private static string Amount(decimal? amount) => amount is { } a ? Cells.Amount(a) : "none";

    private static string Rate(decimal? rate) => rate is { } r ? (r * 100m).ToString("0.00", CultureInfo.InvariantCulture) + " %" : "none";

    private sealed record Options(string Investments, string Budget, int Year, string Accounts, string Out)
    {
        public static Options? Parse(string[] args)
        {
            if (args is not [var investments, var budget, .. var named] || named.Length != 6 || args.Any(string.IsNullOrWhiteSpace) || args.Take(2).Any(a => a.StartsWith("--", StringComparison.Ordinal)))
            {
                return null;
            }

            var values = named.Chunk(2).DistinctBy(p => p[0]).ToDictionary(p => p[0], p => p[1]);
            return values.TryGetValue("--year", out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1 and <= 9999
                && values.TryGetValue("--accounts", out var accounts) && values.TryGetValue("--out", out var output)
                ? new Options(investments, budget, year, accounts, output)
                : null;
        }
    }
}
