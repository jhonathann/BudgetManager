using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>An administration request that can't be carried out; the message is safe to show the operator.</summary>
public sealed class MemberAdministrationException(string message) : Exception(message);

/// <summary>Server-side member administration, used by the admin tool (D15).</summary>
public sealed class MemberAdministration(BudgetDbContext db, PairingService pairing, TimeProvider time)
{
    public const int MaxNameLength = 100;

    /// <summary>Arbitrary constant identifying the bootstrap lock (PostgreSQL advisory lock).</summary>
    private const long BootstrapLockKey = 0x4275_6467_6574_4D67;

    /// <summary>Creates the first admin and a pairing code for their device. Refuses once an admin exists.</summary>
    public Task<IssuedPairingCode> BootstrapAdminAsync(string name, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Admin, async () =>
        {
            // Two bootstraps at once: the second waits here until the first commits, then sees its admin.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({BootstrapLockKey})", cancellationToken);
            if (await db.Members.AnyAsync(m => m.Role == MemberRole.Admin, cancellationToken))
            {
                throw new MemberAdministrationException("An admin already exists. Use add-member or pair-device instead.");
            }
        }, cancellationToken);

    /// <summary>Creates a family member and a pairing code for their device.</summary>
    public Task<IssuedPairingCode> AddMemberAsync(string name, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Member, checkFirst: null, cancellationToken);

    /// <summary>Issues a new pairing code for an existing, active member (e.g. a second device).</summary>
    public async Task<IssuedPairingCode> IssueCodeForAsync(string name, CancellationToken cancellationToken)
    {
        var displayName = ValidName(name);
        var member = await db.Members.SingleOrDefaultAsync(m => m.DisplayName == displayName, cancellationToken)
            ?? throw new MemberAdministrationException($"No member is named '{displayName}'.");
        if (member.DeactivatedAt is not null)
        {
            throw new MemberAdministrationException($"'{displayName}' is deactivated.");
        }

        return await pairing.IssueAsync(member.Id, createdBy: null, cancellationToken);
    }

    /// <summary>A save failed because another member already has this name (e.g. two add-member runs at once).</summary>
    internal static bool IsDuplicateName(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_members_display_name" };

    private async Task<IssuedPairingCode> CreateMemberAsync(string name, MemberRole role, Func<Task>? checkFirst, CancellationToken cancellationToken)
    {
        var displayName = ValidName(name);

        // Member and code are created together, or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (checkFirst is not null)
        {
            await checkFirst();
        }

        if (await db.Members.AnyAsync(m => m.DisplayName == displayName, cancellationToken))
        {
            throw new MemberAdministrationException($"A member named '{displayName}' already exists.");
        }

        var member = new Member { DisplayName = displayName, Role = role, CreatedAt = time.GetUtcNow() };
        db.Members.Add(member);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            var issued = await pairing.IssueAsync(member.Id, createdBy: null, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return issued;
        }
        catch (DbUpdateException error) when (IsDuplicateName(error))
        {
            db.Entry(member).State = EntityState.Detached;
            throw new MemberAdministrationException($"A member named '{displayName}' already exists.");
        }
        catch
        {
            // The transaction rolls back; don't leave a member tracked that was never saved.
            db.Entry(member).State = EntityState.Detached;
            throw;
        }
    }

    private static string ValidName(string name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            throw new MemberAdministrationException($"A member name needs 1 to {MaxNameLength} characters.");
        }

        return trimmed;
    }
}
