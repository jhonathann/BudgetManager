namespace BudgetManager.Domain.Wealth;

/// <summary>
/// One account's record on a date (D35): its value before that date's contribution, and the contribution (+ put in,
/// − taken out; 0 when the record only notes the value).
/// </summary>
public readonly record struct AccountRecord(DateOnly On, decimal ValueBefore, decimal Contribution)
{
    /// <summary>The value once the contribution is in (or the withdrawal out).</summary>
    public decimal ValueAfter => ValueBefore + Contribution;
}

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
        return new ReturnFigures(putIn, value, gain, putIn > 0m ? gain / putIn : null, Rate(flows));
    }

    /// <summary>
    /// The XIRR over the last <see cref="RecentMonths"/> months before the latest record of any of the accounts: each
    /// account starts from its value on its latest record on or before then, as if put in that day. Null when no
    /// account goes back that far (it would be the XIRR since the start).
    /// </summary>
    public static decimal? RecentXirr(IEnumerable<IEnumerable<AccountRecord>> accounts)
    {
        var histories = Histories(accounts);
        if (histories.Count == 0)
        {
            return null;
        }

        var start = histories.Max(h => h[^1].On).AddMonths(-RecentMonths);
        if (!histories.Any(h => h[0].On <= start))
        {
            return null;
        }

        return Rate([.. histories.SelectMany(h => Flows(Window(h, start)))]);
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
            var putIn = history[i].Contribution + (i == 0 ? history[i].ValueBefore : 0m);
            if (putIn != 0m)
            {
                yield return (history[i].On, -putIn);
            }
        }

        yield return (history[^1].On, history[^1].ValueAfter);
    }

    // The rate once the money has been in MinimumDays: from the first flow, always money put in (a record noting no money
    // makes none), to the latest value.
    private static decimal? Rate(List<(DateOnly On, decimal Amount)> flows) =>
        flows.Count == 0 || flows.Max(f => f.On).DayNumber - flows.Min(f => f.On).DayNumber < MinimumDays ? null : Xirr.Of(flows);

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
