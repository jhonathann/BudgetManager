using BudgetManager.Contracts;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Movements;

/// <summary>A movement's values, as sent: its rubro, the day it happened, the amount (+ purchase, − refund), merchant and note.</summary>
public sealed record MovementValues(Guid RubroId, DateOnly OccurredOn, decimal Amount, string? Merchant, string? Note);

/// <summary>
/// Movements (D17, #24): each purchase or refund, in a rubro, counted in the month it happened. Everyone signed in
/// logs, edits and deletes any movement (the budget is pooled); who logged each one is kept, and when it was last
/// edited. As with income (#22):
/// <list type="bullet">
/// <item>A new movement comes with its id, made by the app, so a retry (or the offline outbox replaying it, D6) saves
/// nothing new (<see cref="AppMadeIds"/>): the same values answer with the movement saved before, even if its rubro
/// was archived since; other values are refused at the id. A retry after the movement was deleted saves it again
/// (accepted, as for income; to revisit with the outbox, whose replays make it likelier).</item>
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

    /// <summary>How many rubros the form offers as «Recientes» (#91).</summary>
    public const int RecentCount = 4;

    /// <summary>
    /// A month's movements (<paramref name="month"/> is its first day), in the order they happened, and their total;
    /// and the last <see cref="RecentCount"/> rubros <paramref name="member"/> logged movements in, in any month, the
    /// most recent first (<see cref="RecentRubrosAsync"/>).
    /// </summary>
    public async Task<MovementMonthResponse> MonthAsync(DateOnly month, Guid member, CancellationToken cancellationToken)
    {
        MonthArguments.RequireFirstDay(month);
        var movements = await db.Movements.AsNoTracking().OccurredIn(month)
            .OrderBy(m => m.OccurredOn).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .ToListAsync(cancellationToken);
        var recent = await RecentRubrosAsync(member, cancellationToken);
        return new MovementMonthResponse(month, movements.Sum(m => m.Amount), [.. movements.Select(Response)], recent);
    }

    // The «Recientes» (#91): the rubros a member last logged movements in, newest first, that can still be picked (an
    // archived one would only take a place: archiving a category or concept archives its rubros too). Imported
    // movements don't count: they weren't logged in the app.
    private Task<List<Guid>> RecentRubrosAsync(Guid member, CancellationToken cancellationToken) =>
        db.Movements.AsNoTracking()
            .Where(m => m.CreatedBy == member && m.Source != MovementSource.Import
                && db.Rubros.Any(r => r.Id == m.RubroId && r.ArchivedAt == null))
            .GroupBy(m => m.RubroId)
            .Select(g => new { RubroId = g.Key, Last = g.Max(m => m.CreatedAt) })
            .OrderByDescending(r => r.Last).ThenBy(r => r.RubroId)
            .Take(RecentCount)
            .Select(r => r.RubroId)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Logs a movement under the id the app made for it. Sending it again saves nothing new and answers with the one
    /// saved before (<c>Created</c> false); the id with other values is refused at the id.
    /// </summary>
    public async Task<(MovementResponse Movement, bool Created)> AddAsync(Guid id, MovementValues values, Guid createdBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        AppMadeIds.RequireVersion7(id, IdField, "movement");
        var movement = new Movement { Id = id, CreatedBy = createdBy, CreatedAt = AppMadeIds.Now(time), Source = MovementSource.Manual };
        Apply(Checked(values), movement);
        var (saved, created) = await AppMadeIds.InsertOnceAsync(
            db, movement,
            () => db.Movements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, cancellationToken),
            async () =>
            {
                if (!await db.Rubros.AnyAsync(r => r.Id == movement.RubroId && r.ArchivedAt == null, cancellationToken))
                {
                    throw NotAnActiveRubro();
                }
            },
            cancellationToken);
        return saved switch
        {
            null => throw new ConflictException("The movement was deleted while this one was being saved; try again."),
            _ when created => (Response(saved), true),
            _ when Values(saved) == Values(movement) => (Response(saved), false),
            _ => throw new ConflictException("A movement with this id is already saved, with other values.", IdField),
        };
    }

    /// <summary>
    /// Replaces a movement's values, in one statement, and notes when. A new rubro must be active; a movement may keep a
    /// rubro archived since.
    /// </summary>
    public async Task UpdateAsync(Guid id, MovementValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (v, now) = (Checked(values), time.GetUtcNow());
        var updated = await db.Movements
            .Where(m => m.Id == id && (m.RubroId == v.RubroId || db.Rubros.Any(r => r.Id == v.RubroId && r.ArchivedAt == null)))
            .ExecuteUpdateAsync(
                set => set.SetProperty(m => m.RubroId, v.RubroId)
                    .SetProperty(m => m.OccurredOn, v.OccurredOn)
                    .SetProperty(m => m.Amount, v.Amount)
                    .SetProperty(m => m.Merchant, v.Merchant)
                    .SetProperty(m => m.Note, v.Note)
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

    private static ConflictException NotAnActiveRubro() => new("Choose an active rubro.", RubroField);

    private static MovementResponse Response(Movement m) =>
        new(m.Id, m.RubroId, m.OccurredOn, m.Amount, m.Merchant, m.Note, m.Source, m.CreatedBy, m.CreatedAt, m.UpdatedAt);
}
