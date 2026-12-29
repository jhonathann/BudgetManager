using BudgetManager.Contracts;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Wealth;

/// <summary>
/// The accounts' records (D35, #178): everyone signed in adds, edits and deletes them (the budget is pooled); who noted
/// each one is kept. The rules are Domain's (<see cref="AccountRules"/>, <see cref="Dates.ValidUntilToday"/>):
/// <list type="bullet">
/// <item>A date from 2000 to the family's today; a value before of 0 or more; a new contribution only for an account
/// whose return is followed (an edit may keep one stored before it stopped being followed), and never more taken out
/// than there was. An account has at most one record a day (the database's unique index decides).</item>
/// <item>Only an active account's records change (the user's choice: restore it first). The account's row is held
/// while a record is written and re-checked once held, so an archive at the same moment (which locks the row,
/// <see cref="WealthAccounts.ArchiveAsync"/>) waits for the record and counts it, or goes first and the record is
/// refused. A new record holds it shared, so new records go side by side; an edit, a delete and a day's save hold it
/// alone, so they take turns with everything else on that account. Each write holds one account, or a day's in one
/// statement in a fixed order, so none of them deadlock.</item>
/// <item>A new record comes with its id, made by the app (<see cref="AppMadeIds"/>): sending it again saves nothing
/// new and answers with the record saved before, even if its account was archived since. Accepted edge, as for income
/// and movements: a retry after someone deleted the record saves it again.</item>
/// <item>A day's save (<see cref="SaveDayAsync"/>, «Actualizar saldos») is all or none.</item>
/// </list>
/// </summary>
public sealed class AccountEntries(BudgetDbContext db, TimeProvider time)
{
    private const string DayIndex = "ix_account_entries_account_id_recorded_on";
    private static readonly string IdField = ContractJson.FieldName(nameof(AccountEntryRequest.Id));
    private static readonly string AccountField = ContractJson.FieldName(nameof(AccountEntryRequest.AccountId));
    private static readonly string RecordedOnField = ContractJson.FieldName(nameof(AccountEntryRequest.RecordedOn));
    private static readonly string ValueBeforeField = ContractJson.FieldName(nameof(AccountEntryRequest.ValueBefore));
    private static readonly string ContributionField = ContractJson.FieldName(nameof(AccountEntryRequest.Contribution));
    private static readonly string AccountsField = ContractJson.FieldName(nameof(AccountDayRequest.Accounts));

    /// <summary>
    /// Adds a record under the id the app made for it. Sending the same record again saves nothing new and answers with
    /// the one saved before (<c>Created</c> false); the id with other values is refused at the id.
    /// </summary>
    public async Task<(AccountEntryResponse Entry, bool Created)> AddAsync(
        Guid id, Guid accountId, AccountEntryValues values, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        AppMadeIds.RequireVersion7(id, IdField, "record");
        var v = Checked(values);
        var entry = new AccountEntry
        {
            Id = id,
            AccountId = accountId,
            RecordedOn = v.RecordedOn,
            ValueBefore = v.ValueBefore,
            Contribution = v.Contribution,
            CreatedBy = createdBy,
            CreatedAt = AppMadeIds.Now(time),
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        AccountEntry? saved;
        bool created;
        try
        {
            (saved, created) = await AppMadeIds.InsertOnceAsync(
                db, entry,
                () => db.AccountEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken),
                async () =>
                {
                    var followed = await HoldActiveAsync(accountId, cancellationToken) ?? throw new ConflictException("Choose an active account.", AccountField);
                    entry.Contribution = AccountRules.Contribution(v.Contribution, v.ValueBefore, followed, ContributionField);
                },
                cancellationToken);
        }
        catch (DbUpdateException error) when (IsDayTaken(error.InnerException))
        {
            throw DayTaken();
        }

        await transaction.CommitAsync(cancellationToken);

        // Null only when the id was taken by a record of another account, deleted meanwhile: the id was taken for other
        // values either way. A record of this account can't be deleted meanwhile: a delete holds the account alone.
        return saved switch
        {
            { } row when created => (WealthResponses.Entry(row), true),
            { } row when (row.AccountId, row.RecordedOn, row.ValueBefore, row.Contribution) == (accountId, v.RecordedOn, v.ValueBefore, v.Contribution) =>
                (WealthResponses.Entry(row), false),
            _ => throw new ConflictException("A record with this id is already saved, with other values.", IdField),
        };
    }

    /// <summary>Replaces a record's date and values; its account stays, and must be active.</summary>
    public async Task UpdateAsync(Guid id, AccountEntryValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var v = Checked(values);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var followed = await HoldAccountOfAsync(id, cancellationToken);
        var stored = await db.AccountEntries.Where(e => e.Id == id).Select(e => (decimal?)e.Contribution).SingleOrDefaultAsync(cancellationToken)
            ?? throw RecordGone();
        var contribution = AccountRules.Contribution(v.Contribution, v.ValueBefore, followed, ContributionField, stored);
        await UniqueRows.ChangeAsync(
            () => db.AccountEntries.Where(e => e.Id == id).ExecuteUpdateAsync(
                set => set.SetProperty(e => e.RecordedOn, v.RecordedOn)
                    .SetProperty(e => e.ValueBefore, v.ValueBefore)
                    .SetProperty(e => e.Contribution, contribution),
                cancellationToken),
            error => IsDayTaken(error),
            DayTaken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Deletes a record for good; its account must be active.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldAccountOfAsync(id, cancellationToken);
        if (await db.AccountEntries.Where(e => e.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            throw RecordGone();
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Saves several accounts' records on one date, all or none: each account's record that day is added, or its values
    /// replaced (who noted it first stays). Every account must be active and named once.
    /// </summary>
    public async Task SaveDayAsync(DateOnly recordedOn, IReadOnlyList<AccountDayValue> accounts, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var day = Dates.ValidUntilToday(recordedOn, time, RecordedOnField);
        if (accounts.Count == 0)
        {
            throw new InvalidValueException(AccountsField, "At least one account's value.");
        }

        var values = accounts.Select((a, i) => (Index: i, a.AccountId, ValueBefore: AccountRules.ValueBefore(a.ValueBefore, Field(i, ValueBeforeField)), a.Contribution)).ToList();
        if (values.GroupBy(a => a.AccountId).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new InvalidValueException(Field(twice.Last().Index, AccountField), "Each account once.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var held = await HoldActiveAloneAsync([.. values.Select(a => a.AccountId)], cancellationToken);
        var existing = await db.AccountEntries.Where(e => held.Keys.Contains(e.AccountId) && e.RecordedOn == day).ToDictionaryAsync(e => e.AccountId, cancellationToken);
        var now = AppMadeIds.Now(time);
        foreach (var a in values)
        {
            if (!held.TryGetValue(a.AccountId, out var followed))
            {
                throw new ConflictException("Choose an active account.", Field(a.Index, AccountField));
            }

            var entry = existing.GetValueOrDefault(a.AccountId);
            var contribution = AccountRules.Contribution(a.Contribution, a.ValueBefore, followed, Field(a.Index, ContributionField), entry?.Contribution);
            if (entry is null)
            {
                db.AccountEntries.Add(new AccountEntry
                {
                    AccountId = a.AccountId,
                    RecordedOn = day,
                    ValueBefore = a.ValueBefore,
                    Contribution = contribution,
                    CreatedBy = createdBy,
                    CreatedAt = now,
                });
            }
            else
            {
                (entry.ValueBefore, entry.Contribution) = (a.ValueBefore, contribution);
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            db.ChangeTracker.Clear(); // nothing tracked outlives the call
        }
    }

    /// <summary>Whether <paramref name="error"/> is the one-record-a-day index refusing a record (no other error is).</summary>
    internal static bool IsDayTaken(Exception? error) =>
        error is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: DayIndex };

    /// <summary>The values with the rules that need no account (the date, the value, the contribution's amount), or a refusal at the field.</summary>
    private AccountEntryValues Checked(AccountEntryValues values) => values with
    {
        RecordedOn = Dates.ValidUntilToday(values.RecordedOn, time, RecordedOnField),
        ValueBefore = AccountRules.ValueBefore(values.ValueBefore, ValueBeforeField),
        Contribution = Amounts.Valid(values.Contribution, ContributionField),
    };

    /// <summary>
    /// Holds an active account shared (until the transaction ends), so other new records go side by side, and says
    /// whether its return is followed; null when it isn't there or is archived.
    /// </summary>
    private async Task<bool?> HoldActiveAsync(Guid accountId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<bool>(
            $"SELECT follows_return AS \"Value\" FROM accounts WHERE id = {accountId} AND archived_at IS NULL FOR SHARE").ToListAsync(cancellationToken)) is [var followed]
            ? followed
            : null;

    /// <summary>
    /// Holds the active ones of <paramref name="accountIds"/> alone, in one statement and in id order (so two of these
    /// never deadlock), and says whether each one's return is followed; the others are missing from the answer.
    /// </summary>
    private async Task<Dictionary<Guid, bool>> HoldActiveAloneAsync(Guid[] accountIds, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<HeldAccount>(
                $"SELECT id, follows_return FROM accounts WHERE id = ANY({accountIds}) AND archived_at IS NULL ORDER BY id FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken)).ToDictionary(a => a.Id, a => a.FollowsReturn);

    /// <summary>Holds the active account of a record alone (a record never changes account) and says whether its return is followed.</summary>
    private async Task<bool> HoldAccountOfAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var accountId = await db.AccountEntries.Where(e => e.Id == entryId).Select(e => (Guid?)e.AccountId).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No such record.");
        return (await HoldActiveAloneAsync([accountId], cancellationToken)).TryGetValue(accountId, out var followed)
            ? followed
            : throw new ConflictException("That account is archived: restore it first.");
    }

    private static string Field(int index, string field) => $"{AccountsField}[{index}].{field}";

    private static ConflictException DayTaken() => new("This account already has a record on that day.", RecordedOnField);

    private static NotFoundException RecordGone() => new("No such record."); // deleted meanwhile

    private sealed record HeldAccount(Guid Id, bool FollowsReturn);
}
