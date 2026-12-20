using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import;

/// <summary>
/// The import's local reader (#27, D30): reads the workbook, prints what it found and the check against the sheet's own
/// summary, and writes the import file for the admin tool's <c>import</c> command, unless something couldn't be read.
/// The file holds real names and amounts, so it must end in <see cref="FileSuffix"/> (gitignored, left out of the
/// image's build), be outside any git repository, and not replace a file already there.
/// </summary>
public static class ImportCli
{
    public const int Success = 0;
    public const int Refused = 1;
    public const int UsageError = 2;

    public const string FileSuffix = ".import.json";

    public const string Usage = """
        Usage: BudgetManager.Import <workbook.xlsx> --through <yyyy-MM> --out <file.import.json> --earner "<row>=<member>" ...

          --through   The last month to import (January to it, of its year), e.g. 2026-11.
          --out       Where to write the import file: a new file ending in ".import.json", outside any git repository
                      (it holds real names and amounts).
          --earner    A BUDGET tab income row and the member it is in the app, e.g. --earner "SALARIO A=Ana".
                      One per earner row; "OTROS INGRESOS" is the household's.

        Nothing is written to any database: the admin tool applies the file on the server.
        Exit codes: 0 written, 1 refused (something couldn't be read, or the output path), 2 usage.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (Options.Parse(args) is not { } options)
        {
            error.WriteLine(Usage);
            return UsageError;
        }

        if (OutputProblem(options.Out) is { } problem)
        {
            error.WriteLine(problem);
            return Refused;
        }

        Workbook workbook;
        try
        {
            workbook = Workbook.Open(options.Workbook);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException
                                      or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            error.WriteLine($"Couldn't open the workbook: {e.Message}");
            return Refused;
        }

        var result = BudgetWorkbook.Read(workbook, options.Through, options.Earners);
        foreach (var finding in result.Findings)
        {
            output.WriteLine($"{(finding.IsError ? "ERROR" : "note ")}  {finding.Where}: {finding.What}");
        }

        if (result.Request is not { } request)
        {
            error.WriteLine("Nothing written: fix the errors above and run it again.");
            return Refused;
        }

        var check = Check.Compare(request, result.Summary, result.Months);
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
        // Written whole under a temporary name first (a new file, never over one, still matching the ignore rule), then
        // moved into place (never over a file): a failure leaves no half file with real data under the final name.
        var partial = string.Concat(options.Out.AsSpan(0, options.Out.Length - FileSuffix.Length), ".partial", FileSuffix);
        FileStream stream;
        try
        {
            stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Couldn't write {options.Out}: {e.Message}"); // the temporary name is taken, or the folder isn't there: nothing of ours to remove
            return Refused;
        }

        try
        {
            using (stream)
            {
                stream.Write(JsonSerializer.SerializeToUtf8Bytes(request, ContractJson.Options));
            }

            File.Move(partial, options.Out, overwrite: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(partial); // ours: just written
            error.WriteLine($"Couldn't write {options.Out}: {e.Message}");
            return Refused;
        }

        output.WriteLine($"Written: {options.Out}");
        return Success;
    }

    /// <summary>Why the import file can't go where asked; null when it can.</summary>
    private static string? OutputProblem(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.EndsWith(FileSuffix, StringComparison.Ordinal)) // exactly, as the ignore rules match it
        {
            return $"The import file's name must end in \"{FileSuffix}\" (gitignored: it holds real names and amounts).";
        }

        if (File.Exists(full))
        {
            return $"{full} already exists: choose a new name, or delete it first.";
        }

        for (var folder = Path.GetDirectoryName(full); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git")))
            {
                return $"{full} is inside a git repository ({folder}): write the import file outside it.";
            }
        }

        return null;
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
                    case ("--out", var path):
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
