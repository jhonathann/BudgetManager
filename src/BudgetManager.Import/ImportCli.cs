using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Import;
using BudgetManager.Import.Files;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Wealth;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import;

/// <summary>
/// The import's local reader (#27, D30): reads the workbook, prints what it found and the check against the sheet's own
/// summary, and writes the import file for the admin tool's <c>import</c> command, unless something couldn't be read.
/// Where the file may go is <see cref="ImportFileWriter"/>'s. The wealth history has its own command
/// (<see cref="WealthCli"/>, #182).
/// </summary>
public static class ImportCli
{
    public const string Usage = """
        Usage: BudgetManager.Import <workbook.xlsx> --through <yyyy-MM> --out <file.import.json> --earner "<row>=<member>" ...

          --through   The last month to import (January to it, of its year), e.g. 2026-11.
          --out       Where to write the import file: a new file ending in ".import.json", outside any git repository
                      (it holds real names and amounts).
          --earner    A BUDGET tab income row and the member it is in the app, e.g. --earner "SALARIO A=Ana".
                      One per earner row; "OTROS INGRESOS" is the household's.

        The wealth history has its own command: BudgetManager.Import wealth (alone, it shows how).

        Nothing is written to any database: the admin tool applies the file on the server.
        Exit codes: 0 written, 1 refused (something couldn't be read, or the output path), 2 usage.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args is [WealthCli.Command, .. var rest])
        {
            return WealthCli.Run(rest, output, error, TimeProvider.System);
        }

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

        if (Workbook.TryOpen(options.Workbook, error) is not { } workbook)
        {
            return ExitCodes.Refused;
        }

        var result = BudgetWorkbook.Read(workbook, options.Through, options.Earners);
        Finding.Print((IEnumerable<Finding>)result.Findings, output);
        if (result.Request is { } request)
        {
            PrintCheck(request, Check.Compare(request, result.Summary, result.Months), output);
        }

        return ImportFileWriter.Save(result.Request, options.Out, output, error);
    }

    private static void PrintCheck(ImportRequest request, IReadOnlyList<CheckLine> check, TextWriter output)
    {
        foreach (var line in check.Where(l => !l.Matches))
        {
            output.WriteLine($"DIFFERS  {line.Category} {Months.Format(line.Month)} {Figure(line.Figure)}: read {Cells.Amount(line.Read)}, the sheet says {Cells.Amount(line.Sheet)}");
        }

        output.WriteLine(
            $"{Months.Format(request.FirstMonth!.Value)} to {Months.Format(request.LastMonth!.Value)}: {request.Categories!.Count} categories, " +
            $"{request.Categories.Sum(c => c.Concepts!.Sum(n => n.Rubros!.Count))} rubros, {request.Movements!.Count} movements, " +
            $"{request.Income!.Count} income entries, {request.Allocations!.Count} shares. " +
            (check.All(l => l.Matches)
                ? "Everything matches PPTO. MES (spent and remaining, per category and month)."
                : $"{check.Count(l => !l.Matches)} figures differ from PPTO. MES: review them before applying."));
    }

    private static string Figure(CheckFigure figure) => figure == CheckFigure.Spent ? "spent" : "remaining";

    private sealed record Options(string Workbook, DateOnly Through, string Out, IReadOnlyDictionary<string, string> Earners)
    {
        public static Options? Parse(string[] args)
        {
            if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            (DateOnly? through, string? output) = (null, null);
            var earners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length)
                {
                    return null;
                }

                switch (args[i], args[i + 1])
                {
                    case ("--through", var month) when Months.Parse(month) is { } parsed:
                        through = parsed;
                        break;
                    case ("--out", var path) when !string.IsNullOrWhiteSpace(path):
                        output = path;
                        break;
                    case ("--earner", var pair) when pair.Split('=', 2) is [var row, var member] && row.Trim().Length > 0 && member.Trim().Length > 0:
                        earners[row.Trim()] = member.Trim();
                        break;
                    default:
                        return null;
                }
            }

            return through is { } last && output is not null ? new Options(args[0], last, output, earners) : null;
        }
    }
}
