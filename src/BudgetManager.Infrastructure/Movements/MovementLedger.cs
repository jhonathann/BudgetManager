using BudgetManager.Contracts;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Movements;

/// <summary>A movement's values, as sent: its rubro, the day it happened, the amount (+ purchase, − refund), merchant and note.</summary>
public sealed record MovementValues(Guid RubroId, DateOnly OccurredOn, decimal Amount, string? Merchant, string? Note);

/// <summary>
/// Movements (D17, #24): each purchase or refund, in a rubro, counted in the month it happened. Everyone signed in
/// logs, edits and deletes any movement (the budget is pooled); who logged each one is kept, and when it was last
/// edited. As with income (#22):
/// <list type="bullet">
/// <item>A new movement comes with its id, made by the app, so a retry (or the offline outbox replaying it, D6) saves
/// nothing new: the same values answer with the movement saved before, other values are refused at the id. A retry
/// after the movement was deleted saves it again (accepted, as for income).</item>
/// <item>A new movement, or an edit moving one, needs an active rubro; a movement may keep a rubro archived since
/// (its history stays as it was).</item>
/// <item>Deleting is for good: nothing points at a movement yet.</item>
/// </list>
/// Movements typed here are <see cref="MovementSource.Manual"/>; captured notifications (phase 2) and the
/// spreadsheet import (#27) mark their own. A month's total is calculated, never stored (D17).
/// </summary>
public sealed class MovementLedger(BudgetDbContext db, TimeProvider time)
{
    private static readonly string IdField = ContractJson.FieldName(nameof(MovementRequest.Id));
    private static readonly string RubroField = ContractJson.FieldName(nameof(MovementRequest.RubroId));
    private static readonly string OccurredOnField = ContractJson.FieldName(nameof(MovementRequest.OccurredOn));
    private static readonly string AmountField = ContractJson.FieldName(nameof(MovementRequest.Amount));
    private static readonly string MerchantField = ContractJson.FieldName(nameof(MovementRequest.Merchant));
    private static readonly string NoteField = ContractJson.FieldName(nameof(MovementRequest.Note));

    /// <summary>A month's movements (<paramref name="month"/> is its first day), in the order they happened, and their total.</summary>
    public async Task<MovementMonthResponse> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        MonthArguments.RequireFirstDay(month);
        var movements = await db.Movements.AsNoTracking().OccurredIn(month)
            .OrderBy(m => m.OccurredOn).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .ToListAsync(cancellationToken);
        return new MovementMonthResponse(month, movements.Sum(m => m.Amount), [.. movements.Select(Response)]);
    }

    /// <summary>
    /// Logs a movement under the id the app made for it. Sending it again saves nothing new and answers with the one
    /// saved before (<c>Created</c> false); the id with other values is refused at the id.
    /// </summary>
    public async Task<(MovementResponse Movement, bool Created)> AddAsync(Guid id, MovementValues values, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (id.Version != 7)
        {
            throw new InvalidValueException(IdField, "A new movement's id is a UUID v7 made by the app.");
        }

        var movement = new Movement { Id = id, CreatedBy = createdBy, CreatedAt = Microseconds(time.GetUtcNow()), Source = MovementSource.Manual };
        Apply(Checked(values), movement);
        if (!await db.Rubros.AnyAsync(r => r.Id == movement.RubroId && r.ArchivedAt == null, cancellationToken))
        {
            throw NotAnActiveRubro();
        }

        db.Movements.Add(movement);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (Response(movement), true);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_movements" })
        {
            db.Entry(movement).State = EntityState.Detached;
            var saved = await db.Movements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, cancellationToken)
                ?? throw new ConflictException("The movement was deleted while this one was being saved; try again.");
            return Values(saved) == Values(movement)
                ? (Response(saved), false)
                : throw new ConflictException("A movement with this id is already saved, with other values.", IdField);
        }
        finally
        {
            db.Entry(movement).State = EntityState.Detached; // nothing tracked outlives the call
        }
    }

    /// <summary>
    /// Replaces a movement's values, in one statement, and notes when. A new rubro must be active; a movement may keep a
    /// rubro archived since.
    /// </summary>
    public async Task UpdateAsync(Guid id, MovementValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var movement = new Movement();
        Apply(Checked(values), movement);
        var (rubro, now) = (movement.RubroId, Microseconds(time.GetUtcNow()));
        var updated = await db.Movements
            .Where(m => m.Id == id && (m.RubroId == rubro || db.Rubros.Any(r => r.Id == rubro && r.ArchivedAt == null)))
            .ExecuteUpdateAsync(
                set => set.SetProperty(m => m.RubroId, rubro)
                    .SetProperty(m => m.OccurredOn, movement.OccurredOn)
                    .SetProperty(m => m.Amount, movement.Amount)
                    .SetProperty(m => m.Merchant, movement.Merchant)
                    .SetProperty(m => m.Note, movement.Note)
                    .SetProperty(m => m.UpdatedAt, now),
                cancellationToken);
        if (updated == 0)
        {
            throw await db.Movements.AnyAsync(m => m.Id == id, cancellationToken)
                ? NotAnActiveRubro()
                : new NotFoundException("No such movement.");
        }
    }

    /// <summary>Deletes a movement for good.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.Movements.Where(m => m.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            throw new NotFoundException("No such movement.");
        }
    }

    /// <summary>The values with the rules applied (date, amount, merchant, note), or a refusal at the field.</summary>
    private MovementValues Checked(MovementValues values) => values with
    {
        OccurredOn = Dates.Valid(values.OccurredOn, Dates.Today(time), OccurredOnField),
        Amount = MovementAmounts.Valid(values.Amount, AmountField),
        Merchant = Notes.Valid(values.Merchant, MerchantField),
        Note = Notes.Valid(values.Note, NoteField),
    };

    private static void Apply(MovementValues values, Movement movement) =>
        (movement.RubroId, movement.OccurredOn, movement.Amount, movement.Merchant, movement.Note) =
            (values.RubroId, values.OccurredOn, values.Amount, values.Merchant, values.Note);

    private static MovementValues Values(Movement m) => new(m.RubroId, m.OccurredOn, m.Amount, m.Merchant, m.Note);

    /// <summary>A moment as PostgreSQL keeps it (µs), so a retry answers with the same values.</summary>
    private static DateTimeOffset Microseconds(DateTimeOffset moment) => moment.AddTicks(-(moment.Ticks % 10));

    private static ConflictException NotAnActiveRubro() => new("Choose an active rubro.", RubroField);

    private static MovementResponse Response(Movement m) =>
        new(m.Id, m.RubroId, m.OccurredOn, m.Amount, m.Merchant, m.Note, m.Source, m.CreatedBy, m.CreatedAt, m.UpdatedAt);
}
