using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Wealth;
using BudgetManager.Ui.Budgeting;

namespace BudgetManager.Ui.Wealth;

/// <summary>
/// What «Repartir el ahorro» (D35, #183) starts from: what the budget gave the savings categories in the month, with what
/// they carried, logged already or not (<see cref="Savings"/>, null while it isn't known); the active accounts' fixed
/// contributions added up; and the accounts that share the rest (<see cref="SavingsSplit"/>).
/// </summary>
public sealed record SavingsSplitView(decimal? Savings, decimal Fixed, IReadOnlyList<SplitAccount> Sharing)
{
    public static SavingsSplitView Of(IReadOnlyList<AccountResponse> active, MonthOverviewResponse? budget) =>
        new(
            budget is null ? null : KindTotals.Of(budget.Categories, CategoryKind.Savings).Available,
            active.Sum(a => a.FixedMonthlyContribution ?? 0m),
            [.. active.Where(a => SavingsSplit.Shares(a.FollowsReturn, a.FixedMonthlyContribution)).Select(a => new SplitAccount(a.Id, a.Institution, a.Returns!.Xirr))]);

    /// <summary>The amount proposed to split; null while the savings aren't known.</summary>
    public decimal? Proposed => Savings is { } savings ? SavingsSplit.ToSplit(savings, Fixed) : null;

    /// <summary>Whether the fixed contributions leave nothing of the savings there were.</summary>
    public bool FixedTakeAll => Savings > 0m && Proposed == 0m;

    public bool Nobody => !SavingsSplit.AnyEarning(Sharing);
}

/// <summary>A split as it was calculated: when, and each account's part. It stays as it is until calculated again (the user's choice).</summary>
public sealed record SplitCalculation(DateTimeOffset At, IReadOnlyDictionary<Guid, decimal> Parts)
{
    public decimal Total => Parts.Values.Sum();
}
