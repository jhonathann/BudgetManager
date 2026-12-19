using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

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
        MonthArguments.RequireFirstDay(month);
        var entries = await db.IncomeEntries.AsNoTracking().ReceivedIn(month)
            .OrderBy(i => i.ReceivedOn).ThenBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);
        return new IncomeMonthResponse(month, entries.Sum(e => e.Amount), [.. entries.Select(Response)]);
    }

    /// <summary>
    /// Records an entry under the id the app made for it (<see cref="AppMadeIds"/>). Sending the same entry again (a
    /// retry after no answer) saves nothing new and answers with the entry saved before (<c>Created</c> false), even if
    /// its earner was deactivated since; the id with different values is refused at the id (the app can tell the entry
    /// is already saved). Accepted edge (#22): a retry after the entry was deleted saves it again.
    /// </summary>
    public async Task<(IncomeEntryResponse Entry, bool Created)> AddAsync(Guid id, IncomeEntryValues values, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        AppMadeIds.RequireVersion7(id, IdField, "entry");
        var entry = new IncomeEntry { Id = id, CreatedBy = createdBy, CreatedAt = AppMadeIds.Now(time) };
        Apply(Checked(values), entry);
        var (saved, created) = await AppMadeIds.InsertOnceAsync(
            db, entry,
            () => db.IncomeEntries.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken),
            async () =>
            {
                if (entry.MemberId is { } earner && !await db.Members.AnyAsync(m => m.Id == earner && m.DeactivatedAt == null, cancellationToken))
                {
                    throw NotAnActiveEarner();
                }
            },
            "pk_income_entries", cancellationToken);
        return saved switch
        {
            null => throw new ConflictException("The entry was deleted while this one was being saved; try again."),
            _ when created => (Response(saved), true),
            _ when Values(saved) == Values(entry) => (Response(saved), false),
            _ => throw new ConflictException("An entry with this id is already saved, with other values.", IdField),
        };
    }

    /// <summary>
    /// Replaces an entry's values, in one statement. A new earner must be an active member; an entry may keep naming a
    /// member deactivated since (their past income stays theirs).
    /// </summary>
    public async Task UpdateAsync(Guid id, IncomeEntryValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var v = Checked(values);
        var earner = v.MemberId;
        var updated = await db.IncomeEntries
            .Where(i => i.Id == id && (earner == null || i.MemberId == earner || db.Members.Any(m => m.Id == earner && m.DeactivatedAt == null)))
            .ExecuteUpdateAsync(
                set => set.SetProperty(i => i.MemberId, earner)
                    .SetProperty(i => i.Kind, v.Kind)
                    .SetProperty(i => i.ReceivedOn, v.ReceivedOn)
                    .SetProperty(i => i.Amount, v.Amount)
                    .SetProperty(i => i.Description, v.Description),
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
        var today = Dates.Today(time);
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

    private static IncomeEntryValues Values(IncomeEntry e) => new(e.MemberId, e.Kind, e.ReceivedOn, e.Amount, e.Description);

    private static ConflictException NotAnActiveEarner() => new("Choose an active member, or the household.", MemberField);

    private static IncomeEntryResponse Response(IncomeEntry e) =>
        new(e.Id, e.MemberId, e.Kind, e.ReceivedOn, e.Amount, e.Description, e.CreatedBy, e.CreatedAt);
}
