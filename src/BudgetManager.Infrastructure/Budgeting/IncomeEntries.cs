using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>An income entry's values, as sent: who earned it (null: the household), kind, date received, amount, note.</summary>
public sealed record IncomeValues(Guid? MemberId, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount, string? Description);

/// <summary>
/// Income entries (D14, #22): each payment received, counted in the month it's received in. Everyone signed in
/// records, edits and deletes any entry (the budget is pooled); who recorded each one is kept. Deleting is for good:
/// nothing else points at an entry. A month's total is calculated, never stored (D17).
/// </summary>
public sealed class IncomeEntries(BudgetDbContext db, TimeProvider time)
{
    private static readonly string MemberField = ContractJson.FieldName(nameof(IncomeEntryRequest.MemberId));
    private static readonly string AmountField = ContractJson.FieldName(nameof(IncomeEntryRequest.Amount));
    private static readonly string DescriptionField = ContractJson.FieldName(nameof(IncomeEntryRequest.Description));

    /// <summary>A month's entries, in the order received, and their total.</summary>
    public async Task<IncomeMonthResponse> MonthAsync(int year, int month, CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, month, 1);
        var next = first.AddMonths(1);
        var entries = await db.IncomeEntries.AsNoTracking()
            .Where(i => i.ReceivedOn >= first && i.ReceivedOn < next)
            .OrderBy(i => i.ReceivedOn).ThenBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);
        return new IncomeMonthResponse($"{year:D4}-{month:D2}", entries.Sum(e => e.Amount), [.. entries.Select(Response)]);
    }

    public async Task<IncomeEntryResponse> AddAsync(IncomeValues values, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (amount, description) = Checked(values);
        if (values.MemberId is { } earner)
        {
            await RefuseUnlessActiveAsync(earner, cancellationToken);
        }

        var entry = new IncomeEntry
        {
            MemberId = values.MemberId,
            Kind = values.Kind,
            ReceivedOn = values.ReceivedOn,
            Amount = amount,
            Description = description,
            CreatedBy = createdBy,
            CreatedAt = time.GetUtcNow(),
        };
        db.IncomeEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            db.Entry(entry).State = EntityState.Detached; // nothing tracked outlives the call
        }

        return Response(entry);
    }

    /// <summary>
    /// Replaces an entry's values. A new earner must be an active member; an entry may keep naming a member deactivated
    /// since (their past income stays theirs).
    /// </summary>
    public async Task UpdateAsync(Guid id, IncomeValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (amount, description) = Checked(values);
        var current = await db.IncomeEntries.AsNoTracking().Where(i => i.Id == id).Select(i => new { i.MemberId }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No such income entry.");
        if (values.MemberId is { } earner && earner != current.MemberId)
        {
            await RefuseUnlessActiveAsync(earner, cancellationToken);
        }

        var updated = await db.IncomeEntries.Where(i => i.Id == id).ExecuteUpdateAsync(
            set => set.SetProperty(i => i.MemberId, values.MemberId)
                .SetProperty(i => i.Kind, values.Kind)
                .SetProperty(i => i.ReceivedOn, values.ReceivedOn)
                .SetProperty(i => i.Amount, amount)
                .SetProperty(i => i.Description, description),
            cancellationToken);
        if (updated == 0)
        {
            throw new NotFoundException("No such income entry."); // deleted meanwhile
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

    /// <summary>The amount (more than 0, at most 2 decimals and 12 digits) and the note, or a refusal at the field.</summary>
    private static (decimal Amount, string? Description) Checked(IncomeValues values)
    {
        var amount = Amounts.Valid(values.Amount, AmountField);
        if (amount <= 0)
        {
            throw new InvalidValueException(AmountField, "An income is more than 0.");
        }

        return (amount, Notes.Valid(values.Description, DescriptionField));
    }

    private async Task RefuseUnlessActiveAsync(Guid memberId, CancellationToken cancellationToken)
    {
        if (!await db.Members.AnyAsync(m => m.Id == memberId && m.DeactivatedAt == null, cancellationToken))
        {
            throw new ConflictException("Choose an active member, or the household.", MemberField);
        }
    }

    private static IncomeEntryResponse Response(IncomeEntry e) =>
        new(e.Id, e.MemberId, e.Kind, e.ReceivedOn, e.Amount, e.Description, e.CreatedBy, e.CreatedAt);
}
