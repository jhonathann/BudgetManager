using BudgetManager.Domain.Refusals;

namespace BudgetManager.Import.Reading;

/// <summary>Something the reader noticed: an error stops the import file from being written; a note is for reading.</summary>
public sealed record Finding(bool IsError, string Where, string What)
{
    /// <summary>Prints the findings, one a line, errors marked.</summary>
    public static void Print(IEnumerable<Finding> findings, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(output);
        foreach (var finding in findings)
        {
            output.WriteLine($"{(finding.IsError ? "ERROR" : "note ")}  {finding.Where}: {finding.What}");
        }
    }

    /// <summary>Whether a value passes one of the app's rules; when not, an error with the rule's own message.</summary>
    public static bool Passes<T>(Func<T> rule, string where, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(findings);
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
