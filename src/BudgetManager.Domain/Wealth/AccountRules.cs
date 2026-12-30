using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Wealth;

/// <summary>
/// What an account's settings may be (D35, #178, the user's choices), checked by the screens' service and by the
/// wealth history's reader and import (#182). Each check returns the value as it is saved, or a refusal naming the request field.
/// </summary>
public static class AccountRules
{
    /// <summary>
    /// Whether an account of this kind is something the family has, so may have its return followed or a fixed monthly
    /// contribution: a debt's or a card's value is owed (it would count as money invested, and its payment isn't savings).
    /// </summary>
    public static bool IsHeld(AccountKind kind) => !NetWorth.IsOwed(kind);

    /// <summary>
    /// Whether an account may be archived: only once its latest value is 0, or with no record. An archived account leaves
    /// «Actualizar saldos», so a value left in it would stay in net worth for good.
    /// </summary>
    public static bool CanArchive(IEnumerable<AccountRecord> records) => AccountRecord.Latest(records) is not { } latest || latest.ValueAfter == 0m;

    /// <summary>A record's value before that day's contribution (for a debt or a card, what is owed): 0 or more.</summary>
    public static decimal ValueBefore(decimal value, string field) =>
        IsValueBefore(Amounts.Valid(value, field))
            ? value
            : throw new InvalidValueException(field, "A value is 0 or more (for a debt or a card, what is owed).");

    /// <summary>
    /// A record's contribution (+ put in, − taken out): only an account whose return is followed gets new ones (any
    /// other notes just its value, the user's choice), though an edit may keep the one <paramref name="stored"/> from
    /// when it was followed; and no more is taken out than there was.
    /// </summary>
    public static decimal Contribution(decimal contribution, decimal valueBefore, bool followed, string field, decimal? stored = null)
    {
        if (!MayContribute(Amounts.Valid(contribution, field), followed, stored))
        {
            throw new InvalidValueException(field, "Only an account whose return is followed has contributions: note just its value.");
        }

        return TakesOutNoMore(valueBefore, contribution)
            ? contribution
            : throw new InvalidValueException(field, "No more can be taken out than there was.");
    }

    /// <summary>Whether a value can be a record's value before (<see cref="ValueBefore"/>; a form checks it too).</summary>
    public static bool IsValueBefore(decimal value) => value >= 0m;

    /// <summary>Whether a savings rubro may be linked to the account now (#181): an active one whose return is followed.</summary>
    public static bool MayBeFed(bool followsReturn, bool archived) => followsReturn && !archived;

    /// <summary>
    /// Whether a record may have this contribution: none, or any for an account whose return is followed, or the one
    /// <paramref name="stored"/> from when it was (<see cref="Contribution"/>; a form checks it too).
    /// </summary>
    public static bool MayContribute(decimal contribution, bool followed, decimal? stored) => contribution == 0m || followed || contribution == stored;

    /// <summary>Whether a contribution takes out no more than there was (<see cref="Contribution"/>; a form checks it too).</summary>
    public static bool TakesOutNoMore(decimal valueBefore, decimal contribution) => valueBefore + contribution >= 0m;

    /// <summary>The institution as a name (<see cref="Names"/>); an empty one is none.</summary>
    public static string? Institution(string? institution, string field) =>
        string.IsNullOrWhiteSpace(institution) ? null : Names.Valid(institution, field, what: "name for an institution");

    /// <summary>Whether the return is followed: only for an account the family has (<see cref="IsHeld"/>).</summary>
    public static bool FollowsReturn(bool followed, AccountKind kind, string field) =>
        !followed || IsHeld(kind)
            ? followed
            : throw new InvalidValueException(field, "Only an account the family has can have its return followed, not a debt or a card.");

    /// <summary>The fixed monthly contribution: none, or more than 0 with at most 2 decimals, for an account the family has.</summary>
    public static decimal? FixedContribution(decimal? amount, AccountKind kind, string field)
    {
        if (amount is not { } fixedAmount)
        {
            return null;
        }

        if (Amounts.Valid(fixedAmount, field) <= 0m)
        {
            throw new InvalidValueException(field, "A fixed monthly contribution is more than 0 (or none).");
        }

        return IsHeld(kind)
            ? fixedAmount
            : throw new InvalidValueException(field, "Only an account the family has can have a fixed monthly contribution, not a debt or a card.");
    }
}
