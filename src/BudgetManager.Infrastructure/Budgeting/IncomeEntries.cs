using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>An income entry's values, as sent: who earned it (null: the household), kind, date received, amount, note.</summary>
public sealed record IncomeEntryValues(Guid? MemberId, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount, string? Description);

/// <summary>
/// Income entries (D14, #22): each payment received, counted in the month it's received in. Everyone signed in
/// records, edits and deletes any entry (the budget is pooled); who recorded each one is kept. A new entry comes
/// with its id, made by the app, so a retry saves nothing new. Deleting is for good: nothing else points at an
/// entry. A month's total is calculated, never stored (D17).
/// </summary>
public sealed class IncomeEntries(BudgetDbContext db, TimeProvider time)
{
    private static readonly string IdField = ContractJson.FieldName(nameof(IncomeEntryRequest.Id));
    private static readonly string MemberField = ContractJson.FieldName(nameof(IncomeEntryRequest.MemberId));
    private static readonly string ReceivedOnField = ContractJson.FieldName(nameof(IncomeEntryRequest.ReceivedOn));
    private static readonly string AmountField = ContractJson.FieldName(nameof(IncomeEntryRequest.Amount));
    private static readonly string DescriptionField = ContractJson.FieldName(nameof(IncomeEntryRequest.Description));

    /// <summary>A month's entries (<paramref name="month"/> is its first day), in the order received, and their total.</summary>
    public async Task<IncomeMonthResponse> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var next = month.AddMonths(1);
        var entries = await db.IncomeEntries.AsNoTracking()
            .Where(i => i.ReceivedOn >= month && i.ReceivedOn < next)
            .OrderBy(i => i.ReceivedOn).ThenBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);
        return new IncomeMonthResponse(month, entries.Sum(e => e.Amount), [.. entries.Select(Response)]);
    }

    /// <summary>
    /// Records an entry under the id the app made for it. Sending the same entry again (a retry after no answer)
    /// saves nothing new and answers with the entry saved before (<c>Created</c> false); the id with different values
    /// is refused at the id (the app can tell the entry is already saved). Accepted edges (#22): a retry after the
    /// entry was deleted saves it again, and one after its earner was deactivated is refused at the earner.
    /// </summary>
    public async Task<(IncomeEntryResponse Entry, bool Created)> AddAsync(Guid id, IncomeEntryValues values, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (id.Version != 7)
        {
            throw new InvalidValueException(IdField, "A new entry's id is a UUID v7 made by the app.");
        }

        var now = time.GetUtcNow();
        var entry = new IncomeEntry { Id = id, CreatedBy = createdBy, CreatedAt = now.AddTicks(-(now.Ticks % 10)) }; // as PostgreSQL keeps it (µs), so a retry answers the same values
        Apply(Checked(values), entry);
        if (entry.MemberId is { } earner && !await db.Members.AnyAsync(m => m.Id == earner && m.DeactivatedAt == null, cancellationToken))
        {
            throw NotAnActiveEarner();
        }

        db.IncomeEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (Response(entry), true);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_income_entries" })
        {
            db.Entry(entry).State = EntityState.Detached;
            var saved = await db.IncomeEntries.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken)
                ?? throw new ConflictException("The entry was deleted while this one was being saved; try again.");
            return SameValues(saved, entry)
                ? (Response(saved), false)
                : throw new ConflictException("An entry with this id is already saved, with other values.", IdField);
        }
        finally
        {
            db.Entry(entry).State = EntityState.Detached; // nothing tracked outlives the call
        }
    }

    /// <summary>
    /// Replaces an entry's values, in one statement. A new earner must be an active member; an entry may keep naming a
    /// member deactivated since (their past income stays theirs).
    /// </summary>
    public async Task UpdateAsync(Guid id, IncomeEntryValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var entry = new IncomeEntry();
        Apply(Checked(values), entry);
        var earner = entry.MemberId;
        var updated = await db.IncomeEntries
            .Where(i => i.Id == id && (earner == null || i.MemberId == earner || db.Members.Any(m => m.Id == earner && m.DeactivatedAt == null)))
            .ExecuteUpdateAsync(
                set => set.SetProperty(i => i.MemberId, earner)
                    .SetProperty(i => i.Kind, entry.Kind)
                    .SetProperty(i => i.ReceivedOn, entry.ReceivedOn)
                    .SetProperty(i => i.Amount, entry.Amount)
                    .SetProperty(i => i.Description, entry.Description),
                cancellationToken);
        if (updated == 0)
        {
            throw await db.IncomeEntries.AnyAsync(i => i.Id == id, cancellationToken)
                ? NotAnActiveEarner()
                : new NotFoundException("No such income entry.");
        }
    }

    /// <summary>Deletes an entry for good.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.IncomeEntries.Where(i => i.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            throw new NotFoundException("No such income entry.");
        }
    }

    /// <summary>The values with the rules applied (date, amount, note), or a refusal at the field.</summary>
    private IncomeEntryValues Checked(IncomeEntryValues values)
    {
        // The UTC date on purpose: it is Bogotá's date or the day after, so the server is never stricter than the form.
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        return values with
        {
            ReceivedOn = Dates.Valid(values.ReceivedOn, today, ReceivedOnField),
            Amount = IncomeAmounts.Valid(values.Amount, AmountField),
            Description = Notes.Valid(values.Description, DescriptionField),
        };
    }

    private static void Apply(IncomeEntryValues values, IncomeEntry entry) =>
        (entry.MemberId, entry.Kind, entry.ReceivedOn, entry.Amount, entry.Description) =
            (values.MemberId, values.Kind, values.ReceivedOn, values.Amount, values.Description);

    private static bool SameValues(IncomeEntry a, IncomeEntry b) => Values(a) == Values(b);

    private static IncomeEntryValues Values(IncomeEntry e) => new(e.MemberId, e.Kind, e.ReceivedOn, e.Amount, e.Description);

    private static ConflictException NotAnActiveEarner() => new("Choose an active member, or the household.", MemberField);

    private static IncomeEntryResponse Response(IncomeEntry e) =>
        new(e.Id, e.MemberId, e.Kind, e.ReceivedOn, e.Amount, e.Description, e.CreatedBy, e.CreatedAt);
}
