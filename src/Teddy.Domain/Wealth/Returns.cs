namespace Teddy.Domain.Wealth;

/// <summary>
/// What one account, or several together, earned (D35).
/// </summary>
/// <param name="PutIn">What was put in, net of what was taken out (an opening value counts as put in that day).</param>
/// <param name="Value">The latest value.</param>
/// <param name="Gain">The value minus what was put in.</param>
/// <param name="GainShare">The gain as a share of what was put in (0.124 = 12.4%); null when nothing is left put in.</param>
/// <param name="Xirr">The yearly money-weighted rate (0.089 = 8.9%); null until the money has been in
/// <see cref="Returns.MinimumDays"/> days, or when there is no single rate to find.</param>
public readonly record struct ReturnFigures(decimal PutIn, decimal Value, decimal Gain, decimal? GainShare, decimal? Xirr);

/// <summary>
/// An account at one of its records (D35): what it had earned by then, and what it gained or lost since the record
/// before, without this one's contribution.
/// </summary>
/// <param name="ToDate">Its figures from its first record to this one.</param>
/// <param name="Change">This record's value before its contribution, less the value the record before left; null for the first.</param>
/// <param name="ChangeShare">The change as a share of the value the record before left (0.012 = 1.2%); null for the
/// first, or when that one left nothing.</param>
public readonly record struct RecordFigures(ReturnFigures ToDate, decimal? Change, decimal? ChangeShare);

/// <summary>A month on «Inversiones»' chart (#180): what was put in and the value, at its end.</summary>
public readonly record struct InvestedMonth(DateOnly Month, decimal PutIn, decimal Value);

/// <summary>
/// What an account, a group of accounts or all of them earned (D35): what was put in, the gain and the XIRR. For several
/// accounts the flows are pooled, never an average of their rates. Calculated, never stored.
/// </summary>
public static class Returns
{
    /// <summary>
    /// Below this many days between the first money put in and the latest value, the XIRR is not shown: over a few days
    /// a small gain gives a huge yearly rate (the user's choice: 30, from the first money in, not the first record).
    /// </summary>
    public const int MinimumDays = 30;

    /// <summary>The recent XIRR's window: the last six months (D35).</summary>
    public const int RecentMonths = 6;

    /// <summary>One account's figures.</summary>
    public static ReturnFigures Of(IEnumerable<AccountRecord> records) => Pooled([records]);

    /// <summary>
    /// Several accounts together: what each put in and is worth added up, and one XIRR from all their flows.
    /// </summary>
    public static ReturnFigures Pooled(IEnumerable<IEnumerable<AccountRecord>> accounts)
    {
        var histories = Histories(accounts);
        var flows = histories.SelectMany(Flows).ToList();
        var value = histories.Sum(h => h[^1].ValueAfter);
        var gain = flows.Sum(f => f.Amount); // the flows add up to what is worth less what was put in
        var putIn = value - gain;
        return new ReturnFigures(putIn, value, gain, putIn > 0m ? gain / putIn : null, Rate(histories));
    }

    /// <summary>
    /// What an account had earned by each of its records, and its change since the one before, in their date order (#180,
    /// #204, an account's page). Each one's figures to date are an <see cref="Of"/>, so the cost grows with the square of the records: fine for a
    /// record a month.
    /// </summary>
    public static IReadOnlyList<RecordFigures> ByRecord(IEnumerable<AccountRecord> records)
    {
        var history = Checked(records);
        return [.. history.Select((record, i) =>
        {
            var toDate = Of(history.Take(i + 1));
            if (i == 0)
            {
                return new RecordFigures(toDate, null, null);
            }

            var before = history[i - 1].ValueAfter;
            var change = record.ValueBefore - before;
            return new RecordFigures(toDate, change, before > 0m ? change / before : null);
        })];
    }

    /// <summary>
    /// What was put in and the value of the accounts together at the end of each month (each account's records on or
    /// before that day, as <see cref="Pooled"/> counts them), from the month of the first record of any of them to
    /// <paramref name="through"/>'s; none without records (#180, «Inversiones»' chart).
    /// </summary>
    public static IReadOnlyList<InvestedMonth> ByMonth(IEnumerable<IEnumerable<AccountRecord>> accounts, DateOnly through)
    {
        var histories = Histories(accounts);
        if (histories.Count == 0)
        {
            return [];
        }

        // Each account walked forward once as the months go by, adding what went in and keeping its latest value: linear.
        var first = histories.Min(h => h[0].On);
        var next = new int[histories.Count];
        var putIn = new decimal[histories.Count];
        var value = new decimal[histories.Count];
        var months = new List<InvestedMonth>();
        for (var month = new DateOnly(first.Year, first.Month, 1); month <= through; month = month.AddMonths(1))
        {
            var end = month.AddMonths(1).AddDays(-1);
            for (var i = 0; i < histories.Count; i++)
            {
                for (; next[i] < histories[i].Count && histories[i][next[i]].On <= end; next[i]++)
                {
                    putIn[i] += PutIn(histories[i], next[i]);
                    value[i] = histories[i][next[i]].ValueAfter;
                }
            }

            months.Add(new InvestedMonth(month, putIn.Sum(), value.Sum()));
        }

        return months;
    }

    /// <summary>
    /// The XIRR over the last <see cref="RecentMonths"/> months before the latest record of any of the accounts: each
    /// account starts from its value on its latest record on or before then, as if put in that day. Null when no
    /// account goes back that far with money in it then (it would be the XIRR since the start).
    /// </summary>
    public static decimal? RecentXirr(IEnumerable<IEnumerable<AccountRecord>> accounts) => XirrOverLast(RecentMonths, accounts);

    /// <summary>The XIRR over the last twelve months, as <see cref="RecentXirr"/>'s (#204).</summary>
    public static decimal? TwelveMonthsXirr(IEnumerable<IEnumerable<AccountRecord>> accounts) => XirrOverLast(12, accounts);

    /// <summary>
    /// How much the accounts together go up and down in a year, since their first record (0.059 = 5.9%, #227,
    /// <see cref="Swings"/>); null until they go back twelve months from their latest record, or with too few changes.
    /// </summary>
    public static decimal? Volatility(IEnumerable<IEnumerable<AccountRecord>> accounts) => SwingsOf(accounts, onlyLastYear: false);

    /// <summary>The volatility over the last twelve months, as <see cref="Volatility"/>'s.</summary>
    public static decimal? TwelveMonthsVolatility(IEnumerable<IEnumerable<AccountRecord>> accounts) => SwingsOf(accounts, onlyLastYear: true);

    private static decimal? SwingsOf(IEnumerable<IEnumerable<AccountRecord>> accounts, bool onlyLastYear)
    {
        var histories = Histories(accounts);
        return histories.Count == 0 ? null : Swings.Of(histories, histories.Max(h => h[^1].On).AddMonths(-12), onlyLastYear);
    }

    private static decimal? XirrOverLast(int months, IEnumerable<IEnumerable<AccountRecord>> accounts)
    {
        var histories = Histories(accounts);
        if (histories.Count == 0)
        {
            return null;
        }

        var start = histories.Max(h => h[^1].On).AddMonths(-months);
        var windows = histories.Select(h => (GoesBack: h[0].On <= start, Window: Window(h, start))).ToList();
        if (!windows.Any(w => w.GoesBack && w.Window[0].ValueBefore > 0m))
        {
            return null;
        }

        return Rate([.. windows.Select(w => w.Window)]);
    }

    // An account's history from the window's start: from its latest record on or before then (its first, for an
    // account younger than the window), whose value after is what it starts with, as if put in that day.
    private static List<AccountRecord> Window(List<AccountRecord> history, DateOnly start)
    {
        var first = Math.Max(0, history.Count(r => r.On <= start) - 1);
        return [history[first] with { ValueBefore = history[first].ValueAfter, Contribution = 0m }, .. history.Skip(first + 1)];
    }

    // From the investor's side: what goes in is out of pocket (−), what comes back is +, and the latest value comes back
    // on its date as if taken out. The first record's value before counts as put in that day (the user's choice).
    private static IEnumerable<(DateOnly On, decimal Amount)> Flows(List<AccountRecord> history)
    {
        for (var i = 0; i < history.Count; i++)
        {
            var putIn = PutIn(history, i);
            if (putIn != 0m)
            {
                yield return (history[i].On, -putIn);
            }
        }

        yield return (history[^1].On, history[^1].ValueAfter);
    }

    // What a record put in (− taken out): its contribution, and for the first its value before too (the user's choice: an
    // account first noted with money in it, or history that starts midway).
    private static decimal PutIn(List<AccountRecord> history, int i) => history[i].Contribution + (i == 0 ? history[i].ValueBefore : 0m);

    // The rate once the money has been in MinimumDays (the user's choice): only days with money count, from the first day
    // money went in (a day's flows together) to the last day any account still held money (a record after one that left
    // money in). An account noted once or at nothing, or a nothing noted after all was taken out, stretches nothing.
    private static decimal? Rate(List<List<AccountRecord>> histories)
    {
        var days = histories.SelectMany(h => Flows(h)).GroupBy(f => f.On).Select(g => (On: g.Key, Amount: g.Sum(f => f.Amount))).ToList();
        var firstIn = days.Where(d => d.Amount < 0m).Select(d => (DateOnly?)d.On).Min();
        if (firstIn is null)
        {
            return null; // nothing went in
        }

        // Money that went in and didn't come back the same day was held until a later record: there is a last day.
        var lastHeld = histories.Select(HeldUntil).Max()!.Value;
        return lastHeld.DayNumber - firstIn.Value.DayNumber < MinimumDays ? null : Xirr.Of(days);
    }

    // The last day an account held money: a record after one that left money in it (none for an account noted once).
    private static DateOnly? HeldUntil(List<AccountRecord> history) =>
        Enumerable.Range(1, history.Count - 1).Where(i => history[i - 1].ValueAfter > 0m).Select(i => (DateOnly?)history[i].On).Max();

    // The accounts with any record, each checked (a null list, or a null account: ArgumentNullException, from LINQ).
    private static List<List<AccountRecord>> Histories(IEnumerable<IEnumerable<AccountRecord>> accounts) =>
        [.. accounts.Select(Checked).Where(h => h.Count > 0)];

    // Each account's records by date, at most one a day, none worth less than nothing.
    private static List<AccountRecord> Checked(IEnumerable<AccountRecord> records)
    {
        var history = records.OrderBy(r => r.On).ToList();
        for (var i = 0; i < history.Count; i++)
        {
            if (history[i].ValueBefore < 0m || history[i].ValueAfter < 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(records), history[i], "An account's value cannot be negative.");
            }

            if (i > 0 && history[i].On == history[i - 1].On)
            {
                throw new ArgumentException("An account has at most one record a day.", nameof(records));
            }
        }

        return history;
    }
}
