using System.Data;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Budgeting;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Wealth;

/// <summary>
/// The savings split's calculations (D35, #183): anyone signed in calculates a month's (the budget is pooled), and each one
/// is kept as it was, none replaced or deleted. The rules are Domain's (<see cref="SavingsSplit"/>): here the active
/// accounts' returns are read and the parts saved.
/// </summary>
public sealed class SplitCalculations(BudgetDbContext db, TimeProvider time)
{
    private static readonly string IdField = ContractJson.FieldName(nameof(SplitCalculationRequest.Id));
    private static readonly string AmountField = ContractJson.FieldName(nameof(SplitCalculationRequest.Amount));

    /// <summary>The calculations of the month starting <paramref name="month"/>, the last one first.</summary>
    public async Task<IReadOnlyList<SplitCalculationResponse>> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        MonthArguments.RequireFirstDay(month);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var calculations = await db.SplitCalculations.AsNoTracking().Include(c => c.Parts).Where(c => c.Month == month)
            .OrderByDescending(c => c.CalculatedAt).ThenByDescending(c => c.Id).ToListAsync(cancellationToken);
        return await ResponsesAsync(month, calculations, cancellationToken);
    }

    /// <summary>
    /// Splits <paramref name="amount"/> for the month by the accounts' returns now, and keeps it under the id the app made
    /// for it. Sending it again answers with the one kept before (<c>Created</c> false), whatever the returns are by then; the
    /// id with another month, or another amount in whole pesos, is refused at the id.
    /// </summary>
    public async Task<(SplitCalculationResponse Calculation, bool Created)> CalculateAsync(
        Guid id, DateOnly month, decimal amount, Guid calculatedBy, CancellationToken cancellationToken)
    {
        MonthArguments.RequireFirstDay(month);
        AppMadeIds.RequireVersion7(id, IdField, "calculation");
        if (Amounts.Valid(amount, AmountField) < SavingsSplit.Least)
        {
            throw new InvalidValueException(AmountField, "The amount to split is at least 1 peso.");
        }

        var calculation = new SplitCalculation { Id = id, Month = month, CalculatedBy = calculatedBy, CalculatedAt = AppMadeIds.Now(time) };
        try
        {
            var (saved, created) = await AppMadeIds.InsertOnceAsync(
                db, calculation,
                () => db.SplitCalculations.AsNoTracking().Include(c => c.Parts).SingleOrDefaultAsync(c => c.Id == id, cancellationToken),
                async () =>
                {
                    foreach (var (accountId, part) in SavingsSplit.Of(amount, await SharingAsync(cancellationToken)))
                    {
                        calculation.Parts.Add(new SplitPart { AccountId = accountId, Amount = part });
                    }

                    if (calculation.Parts.Count == 0)
                    {
                        throw new ConflictException("No account can get a part: none that shares the savings has a return above 0.");
                    }
                },
                cancellationToken);

            // Never null: a calculation is never deleted.
            return (saved!.Month, saved.Parts.Sum(p => p.Amount)) == (month, SavingsSplit.Whole(amount))
                ? ((await ResponsesAsync(month, [saved], cancellationToken))[0], created)
                : throw new ConflictException("A calculation with this id is already saved, with another month or amount.", IdField);
        }
        finally
        {
            db.ChangeTracker.Clear(); // the parts too: nothing tracked outlives the call
        }
    }

    // The active accounts that share the savings, with their XIRR as «Inversiones» shows it.
    private async Task<List<SplitAccount>> SharingAsync(CancellationToken cancellationToken)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var accounts = (await db.Accounts.AsNoTracking().Where(a => a.ArchivedAt == null).OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(cancellationToken))
            .Where(a => SavingsSplit.Shares(a.FollowsReturn, a.FixedMonthlyContribution)).ToList();
        var ids = accounts.Select(a => a.Id).ToList();
        var records = (await db.AccountEntries.AsNoTracking().Where(e => ids.Contains(e.AccountId)).ToListAsync(cancellationToken))
            .ToLookup(e => e.AccountId, e => e.Record);
        return [.. accounts.Select(a => new SplitAccount(a.Id, a.Institution, Returns.Of(records[a.Id]).Xirr))];
    }

    private async Task<IReadOnlyList<SplitCalculationResponse>> ResponsesAsync(
        DateOnly month, IReadOnlyList<SplitCalculation> calculations, CancellationToken cancellationToken)
    {
        var next = month.AddMonths(1);
        var records = (await db.AccountEntries.AsNoTracking().Where(e => e.RecordedOn >= month && e.RecordedOn < next).ToListAsync(cancellationToken))
            .ToLookup(e => e.AccountId, e => e.Record);
        return
        [
            .. calculations.Select(c => new SplitCalculationResponse(c.Id, c.CalculatedBy, c.CalculatedAt,
            [
                .. c.Parts.OrderBy(p => p.AccountId)
                    .Select(p => new SplitPartResponse(p.AccountId, p.Amount, SavingsSplit.NotedOn(month, records[p.AccountId]))),
            ])),
        ];
    }
}
