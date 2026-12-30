using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Persistence;
using BudgetManager.Infrastructure.Wealth;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Import;

/// <summary>An account the import created: its settings, its records' span and what the app calculates from them.</summary>
public sealed record ImportedAccount(
    string Name, AccountKind Kind, string? Institution, string? Owner, bool FollowsReturn, int Records, DateOnly First, DateOnly Last, ReturnFigures Figures);

/// <summary>What a wealth import saved, or would have saved (a dry run, <see cref="Saved"/> false).</summary>
/// <param name="LoggedBy">The member the records are logged by.</param>
/// <param name="Accounts">The accounts, in the file's order.</param>
/// <param name="Followed">The accounts whose return is followed, together (their flows pooled, D35).</param>
/// <param name="Saved">False for a dry run.</param>
public sealed record WealthImportSummary(string LoggedBy, IReadOnlyList<ImportedAccount> Accounts, ReturnFigures Followed, bool Saved);

/// <summary>
/// The wealth history's import (#182, D35): the accounts and records the local reader wrote, applied by the admin tool in
/// one transaction (<see cref="ImportTransaction"/>).
/// <list type="bullet">
/// <item>The file is checked first (<see cref="WealthImportFile"/>), then against the database: every owner, and the
/// member it's logged by, is an active member (named exactly), and the app has no account yet, archived ones included
/// (the user's choice: it only fills an empty «Patrimonio»), so running it twice can't double anything.</item>
/// <item>A name the database finds taken although the file's check didn't (written differently, <see cref="AccountNames"/>)
/// is refused clearly.</item>
/// </list>
/// </summary>
public sealed class WealthImport(BudgetDbContext db, TimeProvider time)
{
    /// <summary>Applies the file, its records logged by the member named <paramref name="loggedBy"/>; a dry run then rolls back.</summary>
    public async Task<WealthImportSummary> ApplyAsync(WealthImportRequest request, string? loggedBy, bool dryRun, CancellationToken cancellationToken)
    {
        var file = WealthImportFile.Checked(request, time);
        try
        {
            return await ImportTransaction.RunAsync(
                db, $"LOCK TABLE accounts, account_entries IN SHARE ROW EXCLUSIVE MODE", loggedBy, dryRun,
                async members =>
                {
                    await SaveAsync(file, members, cancellationToken);
                    return new WealthImportSummary(
                        members.LoggedByName,
                        [.. file.Select(a => new ImportedAccount(a.Name, a.Kind, a.Institution, a.Owner, a.FollowsReturn, a.Records.Count, a.Records[0].On, a.Records[^1].On, Returns.Of(a.Records)))],
                        Returns.Pooled(file.Where(a => a.FollowsReturn).Select(a => a.Records)),
                        Saved: !dryRun);
                },
                cancellationToken);
        }
        catch (Exception exception) when (ImportTransaction.Failure(exception) is { } clash && WealthAccounts.IsNameTaken(clash))
        {
            throw new ConflictException(
                "Two account names of one institution in the file look the same but are written differently (an accent typed as a separate mark, say): rename one of them.",
                inner: clash); // the database's error only, not the save's tracked rows (the file's names and amounts)
        }
    }

    private async Task SaveAsync(IReadOnlyList<CheckedAccount> file, ImportMembers members, CancellationToken cancellationToken)
    {
        var owners = file.Select(a => members.Optional(a.Owner, a.OwnerField)).ToList();
        if (await db.Accounts.CountAsync(cancellationToken) is > 0 and var existing)
        {
            throw new ConflictException($"The app already has {existing} accounts (archived ones count): the import only fills an empty «Patrimonio».");
        }

        var now = AppMadeIds.Now(time);
        foreach (var (wanted, owner) in file.Zip(owners))
        {
            var account = new Account
            {
                Name = wanted.Name,
                Kind = wanted.Kind,
                Institution = wanted.Institution,
                OwnerMemberId = owner,
                FollowsReturn = wanted.FollowsReturn,
                CreatedAt = now,
            };
            db.Accounts.Add(account);
            db.AccountEntries.AddRange(wanted.Records.Select(r => new AccountEntry
            {
                AccountId = account.Id,
                RecordedOn = r.On,
                ValueBefore = r.ValueBefore,
                Contribution = r.Contribution,
                CreatedBy = members.LoggedBy,
                CreatedAt = now,
            }));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
