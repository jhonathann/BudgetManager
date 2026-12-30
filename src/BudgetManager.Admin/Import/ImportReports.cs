using System.Globalization;
using BudgetManager.Infrastructure.Import;

namespace BudgetManager.Admin.Import;

/// <summary>What each import prints when it's done, or for a dry run: what it would have saved.</summary>
internal static class ImportReports
{
    public static async Task WriteAsync(ImportSummary summary, TextWriter output)
    {
        static string Tally(string what, TreeTally tally) => $"{what}: {Count(tally.Created)} created, {Count(tally.Matched)} already there.";

        await output.WriteLineAsync(Outcome(summary.Saved));
        await output.WriteLineAsync($"Months: {summary.FirstMonth:yyyy-MM} to {summary.LastMonth:yyyy-MM}, logged by {summary.LoggedBy}.");
        await output.WriteLineAsync($"{Tally("Categories", summary.Categories)} {Tally("Concepts", summary.Concepts)} {Tally("Rubros", summary.Rubros)}");
        foreach (var change in summary.OpeningBalances)
        {
            await output.WriteLineAsync($"Opening balance of {change.Category}: {Amount(change.Before)} -> {Amount(change.After)}.");
        }

        await output.WriteLineAsync($"Income: {Count(summary.IncomeEntries)} entries, {Amount(summary.IncomeTotal)}.");
        await output.WriteLineAsync($"Shares: {Count(summary.Allocations)}.");
        await output.WriteLineAsync($"Movements: {Count(summary.Movements)}, {Amount(summary.MovementsTotal)}.");
    }

    /// <summary>A line an account, with the figures the app shows, to compare with the reader's report (which has the sheet's).</summary>
    public static async Task WriteAsync(WealthImportSummary summary, TextWriter output)
    {
        await output.WriteLineAsync(Outcome(summary.Saved));
        await output.WriteLineAsync($"Accounts: {Count(summary.Accounts.Count)}, with {Count(summary.Accounts.Sum(a => a.Records))} records, logged by {summary.LoggedBy}.");
        foreach (var account in summary.Accounts)
        {
            var institution = account.Institution is { } name ? $" at {name}" : "";
            var figures = account.FollowsReturn
                ? $"put in {Amount(account.Figures.PutIn)}, value {Amount(account.Figures.Value)}, XIRR {Rate(account.Figures.Xirr)}"
                : $"value {Amount(account.Figures.Value)}";
            await output.WriteLineAsync(
                $"{account.Name}{institution} ({account.Kind}, {account.Owner ?? "the family"}): " +
                $"{Count(account.Records)} records, {account.First:yyyy-MM-dd} to {account.Last:yyyy-MM-dd}; {figures}.");
        }

        await output.WriteLineAsync(
            $"Followed accounts together: put in {Amount(summary.Followed.PutIn)}, value {Amount(summary.Followed.Value)}, XIRR {Rate(summary.Followed.Xirr)}.");
    }

    private static string Outcome(bool saved) => saved
        ? "Imported."
        : "Dry run: everything was checked and nothing was saved. Run it again without --dry-run to import.";

    private static string Amount(decimal amount) => amount.ToString("#,##0.##", CultureInfo.InvariantCulture);

    private static string Count(int count) => count.ToString("#,##0", CultureInfo.InvariantCulture);

    private static string Rate(decimal? rate) => rate is { } r ? (r * 100m).ToString("0.00", CultureInfo.InvariantCulture) + " %" : "none";
}
