using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Wealth;

/// <summary>
/// The accounts' settings, for admins (D35, #178). Archive, don't delete, as the category tree:
/// <list type="bullet">
/// <item>Names are unique among the active accounts of one institution, capitals ignored (the database's unique index
/// decides, so two admins adding the same name at once can't both succeed). The institution is trimmed, and an empty
/// one is none.</item>
/// <item>Only an account the family has can have its return followed or a fixed monthly contribution
/// (<see cref="AccountRules"/>); the contribution is more than 0. Its kind may change at any time (the user's choice):
/// its history then counts as the new kind.</item>
/// <item>The owner is an active member (held until saved, so deactivating them at the same moment waits), or none;
/// an edit may keep an owner deactivated since.</item>
/// <item>Only active accounts change; an edit holds the account's row, so an archive at the same moment waits for it,
/// or goes first and the edit is refused. An account is archived only once its latest value is 0
/// (<see cref="AccountRules.CanArchive"/>): its row is locked while that is checked, so a record noted at the same
/// moment (which holds the row, #178 part 3) waits for the archive, or goes first and is counted. Restoring needs its
/// name free again.</item>
/// </list>
/// </summary>
public sealed class WealthAccounts(BudgetDbContext db, TimeProvider time)
{
    private const string NameIndex = "ix_accounts_institution_name";
    private static readonly string NameField = ContractJson.FieldName(nameof(AccountRequest.Name));
    private static readonly string InstitutionField = ContractJson.FieldName(nameof(AccountRequest.Institution));
    private static readonly string OwnerField = ContractJson.FieldName(nameof(AccountRequest.OwnerMemberId));
    private static readonly string FollowsReturnField = ContractJson.FieldName(nameof(AccountRequest.FollowsReturn));
    private static readonly string FixedField = ContractJson.FieldName(nameof(AccountRequest.FixedMonthlyContribution));

    public async Task<AccountResponse> AddAsync(AccountValues values, CancellationToken cancellationToken)
    {
        var account = Settings(values);
        account.CreatedAt = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldActiveOwnerAsync(account.OwnerMemberId, cancellationToken);
        await UniqueRows.AddAsync(db, account, error => IsNameTaken(error), () => NameTaken(account), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return WealthResponses.Listed(account, [], Months.Of(Dates.FamilyToday(time)));
    }

    /// <summary>
    /// Sets an active account's settings, every one of them (a missing institution or owner clears it). The account's
    /// row is held while it is checked and changed, so an archive or another edit at the same moment waits.
    /// </summary>
    public async Task UpdateAsync(Guid id, AccountValues values, CancellationToken cancellationToken)
    {
        var wanted = Settings(values);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var current = await db.Accounts.FromSql($"SELECT * FROM accounts WHERE id = {id} FOR NO KEY UPDATE").AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("No such account.");
        if (current.ArchivedAt is not null)
        {
            throw new ConflictException("That account is archived: restore it first.");
        }

        if (wanted.OwnerMemberId != current.OwnerMemberId)
        {
            await HoldActiveOwnerAsync(wanted.OwnerMemberId, cancellationToken);
        }

        await UniqueRows.ChangeAsync(
            () => db.Accounts.Where(a => a.Id == id).ExecuteUpdateAsync(
                set => set.SetProperty(a => a.Name, wanted.Name)
                    .SetProperty(a => a.Kind, wanted.Kind)
                    .SetProperty(a => a.Institution, wanted.Institution)
                    .SetProperty(a => a.OwnerMemberId, wanted.OwnerMemberId)
                    .SetProperty(a => a.FollowsReturn, wanted.FollowsReturn)
                    .SetProperty(a => a.FixedMonthlyContribution, wanted.FixedMonthlyContribution),
                cancellationToken),
            error => IsNameTaken(error),
            () => NameTaken(wanted));

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Archives an account whose latest value is 0 (or that has no record). Returns false if it was archived already.
    /// </summary>
    public async Task<bool> ArchiveAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var archivedAt = await db.Database.SqlQuery<DateTimeOffset?>(
            $"SELECT archived_at AS \"Value\" FROM accounts WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);
        if (archivedAt.Count == 0)
        {
            throw new NotFoundException("No such account.");
        }

        if (archivedAt[0] is not null)
        {
            return false;
        }

        var entries = await db.AccountEntries.AsNoTracking().Where(e => e.AccountId == id).ToListAsync(cancellationToken);
        if (!AccountRules.CanArchive(entries.Select(e => e.Record)))
        {
            throw new ConflictException("An account is archived only once its latest value is 0: note its closing value first.");
        }

        await db.Accounts.Where(a => a.Id == id).ExecuteUpdateAsync(set => set.SetProperty(a => a.ArchivedAt, time.GetUtcNow()), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Restores an archived account, if its name is free. Returns false if it was active already.</summary>
    public async Task<bool> RestoreAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such account.");
        if (account.ArchivedAt is not { } archivedAt)
        {
            return false;
        }

        return await UniqueRows.ChangeAsync(
            () => db.Accounts.Where(a => a.Id == id && a.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.ArchivedAt, (DateTimeOffset?)null), cancellationToken),
            error => IsNameTaken(error),
            () => new ConflictException($"{Taken(account)}: rename one of them first.")) > 0; // 0: another restore got there first
    }

    /// <summary>The account the values describe, as it is saved, or the refusal of the first value that breaks a rule.</summary>
    private static Account Settings(AccountValues values) => new()
    {
        Name = Names.Valid(values.Name, field: NameField, what: "name for an account"),
        Kind = values.Kind,
        Institution = AccountRules.Institution(values.Institution, InstitutionField),
        OwnerMemberId = values.OwnerMemberId,
        FollowsReturn = AccountRules.FollowsReturn(values.FollowsReturn, values.Kind, FollowsReturnField),
        FixedMonthlyContribution = AccountRules.FixedContribution(values.FixedMonthlyContribution, values.Kind, FixedField),
    };

    /// <summary>An owner must be an active member; held until saved, so a deactivation at the same moment waits.</summary>
    private async Task HoldActiveOwnerAsync(Guid? owner, CancellationToken cancellationToken)
    {
        if (owner is not { } member)
        {
            return;
        }

        var active = await db.Database.SqlQuery<bool>(
            $"SELECT deactivated_at IS NULL AS \"Value\" FROM members WHERE id = {member} FOR SHARE").ToListAsync(cancellationToken);
        if (active is not [true])
        {
            throw new ConflictException("Choose an active member, or none for the family's.", OwnerField);
        }
    }

    private static string Taken(Account account) => account.Institution is { } institution
        ? $"There's already an active account named '{account.Name}' at '{institution}'"
        : $"There's already an active account named '{account.Name}' without an institution";

    private static ConflictException NameTaken(Account account) => new($"{Taken(account)}.", NameField);

    /// <summary>Whether <paramref name="error"/> is the account names' unique index refusing a name (no other error is).</summary>
    internal static bool IsNameTaken(Exception? error) =>
        error is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: NameIndex };
}
