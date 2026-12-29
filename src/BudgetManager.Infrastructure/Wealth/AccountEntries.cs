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
/// <item>A date from 2000 to today; a value before of 0 or more; a contribution only for an account whose return is
/// followed, and never more taken out than there was. An account has at most one record a day (the database's unique
/// index decides).</item>
/// <item>Only an active account's records change (the user's choice: restore it first). The account's row is held
/// while a record is written and re-checked once held, so an archive at the same moment (which locks the row,
/// <see cref="WealthAccounts.ArchiveAsync"/>) waits for the record and counts it, or goes first and the record is
/// refused. The account is always held before a record's row, as a day's save does, so the two never deadlock.</item>
/// <item>A new record comes with its id, made by the app (<see cref="AppMadeIds"/>): sending it again saves nothing
/// new and answers with the record saved before, even if its account was archived since.</item>
/// <item>A day's save (<see cref="SaveDayAsync"/>, «Actualizar saldos») holds every account it names more strongly, so
/// it and a single record on the same accounts take turns: all of it is saved, or none.</item>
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
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await SavedAsync(id, cancellationToken) is { } before)
        {
            return Retried(before, accountId, v);
        }

        var followed = await HoldActiveAsync(accountId, cancellationToken) ?? throw new ConflictException("Choose an active account.", AccountField);
        var entry = new AccountEntry
        {
            Id = id,
            AccountId = accountId,
            RecordedOn = v.RecordedOn,
            ValueBefore = v.ValueBefore,
            Contribution = AccountRules.Contribution(v.Contribution, v.ValueBefore, followed, ContributionField),
            CreatedBy = createdBy,
            CreatedAt = AppMadeIds.Now(time),
        };
        db.AccountEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } clash)
        {
            if (IsDayTaken(clash))
            {
                throw DayTaken();
            }

            // Saved meanwhile under the same id, by a retry racing this one (the save's savepoint keeps the transaction usable).
            db.Entry(entry).State = EntityState.Detached;
            return Retried(await SavedAsync(id, cancellationToken) ?? throw RetryLost(), accountId, v);
        }
        finally
        {
            db.Entry(entry).State = EntityState.Detached; // nothing tracked outlives the call
        }

        await transaction.CommitAsync(cancellationToken);
        return (Response(entry), true);
    }

    /// <summary>Replaces a record's date and values; its account stays, and must be active.</summary>
    public async Task UpdateAsync(Guid id, AccountEntryValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var v = Checked(values);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var followed = await HoldAccountOfAsync(id, cancellationToken);
        var contribution = AccountRules.Contribution(v.Contribution, v.ValueBefore, followed, ContributionField);
        var updated = await UniqueRows.ChangeAsync(
            () => db.AccountEntries.Where(e => e.Id == id).ExecuteUpdateAsync(
                set => set.SetProperty(e => e.RecordedOn, v.RecordedOn)
                    .SetProperty(e => e.ValueBefore, v.ValueBefore)
                    .SetProperty(e => e.Contribution, contribution),
                cancellationToken),
            error => IsDayTaken(error),
            DayTaken);
        if (updated == 0)
        {
            throw new NotFoundException("No such record."); // deleted meanwhile
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Deletes a record for good; its account must be active.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldAccountOfAsync(id, cancellationToken);
        if (await db.AccountEntries.Where(e => e.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            throw new NotFoundException("No such record."); // deleted meanwhile
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Saves several accounts' records on one date, all or none: each account's record that day is added, or its values
    /// replaced (who noted it first stays). Every account must be active and named once. Returns how many were saved.
    /// </summary>
    public async Task<int> SaveDayAsync(DateOnly recordedOn, IReadOnlyList<AccountDayValue> accounts, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var day = Dates.ValidUntilToday(recordedOn, Dates.Today(time), RecordedOnField);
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
        var contributions = new Dictionary<Guid, decimal>();
        foreach (var a in values.OrderBy(a => a.AccountId)) // always in the same order, so two saves never deadlock
        {
            var followed = await HoldActiveForDayAsync(a.AccountId, cancellationToken)
                ?? throw new ConflictException("Choose an active account.", Field(a.Index, AccountField));
            contributions[a.AccountId] = AccountRules.Contribution(a.Contribution, a.ValueBefore, followed, Field(a.Index, ContributionField));
        }

        var ids = contributions.Keys.ToList();
        var existing = await db.AccountEntries.Where(e => ids.Contains(e.AccountId) && e.RecordedOn == day).ToDictionaryAsync(e => e.AccountId, cancellationToken);
        var now = AppMadeIds.Now(time);
        foreach (var a in values)
        {
            if (existing.TryGetValue(a.AccountId, out var entry))
            {
                (entry.ValueBefore, entry.Contribution) = (a.ValueBefore, contributions[a.AccountId]);
            }
            else
            {
                db.AccountEntries.Add(new AccountEntry
                {
                    AccountId = a.AccountId,
                    RecordedOn = day,
                    ValueBefore = a.ValueBefore,
                    Contribution = contributions[a.AccountId],
                    CreatedBy = createdBy,
                    CreatedAt = now,
                });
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

        return values.Count;
    }

    /// <summary>The values with the rules that need no account (the date, the value, the contribution's amount), or a refusal at the field.</summary>
    private AccountEntryValues Checked(AccountEntryValues values) => values with
    {
        RecordedOn = Dates.ValidUntilToday(values.RecordedOn, Dates.Today(time), RecordedOnField),
        ValueBefore = AccountRules.ValueBefore(values.ValueBefore, ValueBeforeField),
        Contribution = Amounts.Valid(values.Contribution, ContributionField),
    };

    /// <summary>
    /// Holds an active account (until the transaction ends) and says whether its return is followed; null when it isn't
    /// there or is archived.
    /// </summary>
    private async Task<bool?> HoldActiveAsync(Guid accountId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<bool>(
            $"SELECT follows_return AS \"Value\" FROM accounts WHERE id = {accountId} AND archived_at IS NULL FOR SHARE").ToListAsync(cancellationToken)) is [var followed]
            ? followed
            : null;

    /// <summary>As <see cref="HoldActiveAsync"/>, held so that single records and other days' saves on it wait for this one.</summary>
    private async Task<bool?> HoldActiveForDayAsync(Guid accountId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<bool>(
            $"SELECT follows_return AS \"Value\" FROM accounts WHERE id = {accountId} AND archived_at IS NULL FOR NO KEY UPDATE").ToListAsync(cancellationToken)) is [var followed]
            ? followed
            : null;

    /// <summary>Holds the active account of a record (a record never changes account) and says whether its return is followed.</summary>
    private async Task<bool> HoldAccountOfAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var accountId = await db.AccountEntries.Where(e => e.Id == entryId).Select(e => (Guid?)e.AccountId).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No such record.");
        return await HoldActiveAsync(accountId, cancellationToken) ?? throw new ConflictException("That account is archived: restore it first.");
    }

    private Task<AccountEntry?> SavedAsync(Guid id, CancellationToken cancellationToken) =>
        db.AccountEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

    /// <summary>A retry: the record saved before when the values are the same, a refusal at the id otherwise.</summary>
    private static (AccountEntryResponse, bool) Retried(AccountEntry saved, Guid accountId, AccountEntryValues values) =>
        (saved.AccountId, saved.RecordedOn, saved.ValueBefore, saved.Contribution) == (accountId, values.RecordedOn, values.ValueBefore, values.Contribution)
            ? (Response(saved), false)
            : throw new ConflictException("A record with this id is already saved, with other values.", IdField);

    /// <summary>Whether <paramref name="error"/> is the one-record-a-day index refusing a record (no other error is).</summary>
    internal static bool IsDayTaken(Exception? error) =>
        error is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: DayIndex };

    private static string Field(int index, string field) => $"{AccountsField}[{index}].{field}";

    private static ConflictException DayTaken() => new("This account already has a record on that day.", RecordedOnField);

    private static ConflictException RetryLost() => new("The record was deleted while this one was being saved; try again.");

    private static AccountEntryResponse Response(AccountEntry e) => WealthResponses.Entry(e);
}
