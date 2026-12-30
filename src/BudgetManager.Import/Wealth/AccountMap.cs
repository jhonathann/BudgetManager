using System.Text.Json;
using System.Text.Json.Serialization;
using BudgetManager.Contracts;
using BudgetManager.Domain.Accounts;
using BudgetManager.Import.Reading;

namespace BudgetManager.Import.Wealth;

/// <summary>
/// Which account each part of the sheets is (#182): what the sheets don't say (kind, institution, owner), in a JSON file
/// kept out of the repository (D12: it names the members). A tab or row left out isn't imported.
/// </summary>
/// <param name="Tabs">The investments workbook's account tabs: accounts whose return is followed.</param>
/// <param name="Rows">The net-worth tab's rows: accounts that only note their value.</param>
public sealed record AccountMap(IReadOnlyList<TabAccount>? Tabs, IReadOnlyList<RowAccount>? Rows)
{
    /// <summary>How the file's name must end: gitignored, so a file saved in the repository by mistake is never committed.</summary>
    public const string Suffix = ".accounts.json";

    // A misspelled or repeated setting is refused rather than silently left out.
    private static readonly JsonSerializerOptions Strict = new(ContractJson.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false };

    /// <summary>The map in the file at <paramref name="path"/>, or null, saying why on <paramref name="error"/>, when it can't be read.</summary>
    public static AccountMap? TryRead(string path, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(error);
        if (!path.EndsWith(Suffix, StringComparison.Ordinal)) // exactly, as the ignore rules match it
        {
            error.WriteLine($"The accounts file's name must end in \"{Suffix}\" (gitignored: it names the members and their institutions).");
            return null;
        }

        try
        {
            if (JsonSerializer.Deserialize<AccountMap>(File.ReadAllText(path), Strict) is { } map)
            {
                return map;
            }

            error.WriteLine("Couldn't read the accounts file: it is empty (null).");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            error.WriteLine($"Couldn't read the accounts file {path}: {e.Message}");
        }

        return null;
    }

    /// <summary>An error per tab or row used more than once, as the workbooks match them (rows by <see cref="Labels.Same"/>).</summary>
    public IEnumerable<Finding> Repeated() =>
        Repeated((Tabs ?? []).Select(t => t?.Tab), t => t.Trim(), "tab").Concat(Repeated((Rows ?? []).Select(r => r?.Row), Labels.Key, "row"));

    private static IEnumerable<Finding> Repeated(IEnumerable<string?> places, Func<string, string> key, string what) =>
        places.OfType<string>().GroupBy(key).Where(g => g.Count() > 1)
            .Select(g => new Finding(true, g.First(), $"This {what} is in the accounts file more than once."));
}

/// <summary>An account tab of the investments workbook. Without a name, the account takes the tab's; without an owner, it is the family's.</summary>
public sealed record TabAccount(string? Tab, AccountKind? Kind, string? Name, string? Institution, string? Owner);

/// <summary>
/// A row of the net-worth tab, by its label. <see cref="HeldSince"/> is for something the family already had before the
/// tab's year: its first value there is noted on that day too, so net worth doesn't jump when the tab starts.
/// </summary>
public sealed record RowAccount(string? Row, AccountKind? Kind, string? Name, string? Institution, string? Owner, DateOnly? HeldSince);
