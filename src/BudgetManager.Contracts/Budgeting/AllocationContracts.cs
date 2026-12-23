namespace BudgetManager.Contracts.Budgeting;

/// <summary>
/// A month's budget (D17, #23): each category's share of the month's income. A month never saved follows the last
/// saved month before it: <see cref="SharesFrom"/> is the month the shares come from (this one when it has its own,
/// an earlier one when copied from it, null when none was ever saved). <see cref="Income"/> is the month's income,
/// to show each share in pesos. The categories are the active ones in the family's order, and any archived one
/// that still has a share in these shares. <see cref="BudgetStartsOn"/> is the first month with saved shares (null
/// when none is): saving an earlier month moves it back (D14, #26), so the screen asks first.
/// </summary>
public sealed record AllocationMonthResponse(
    DateOnly Month, DateOnly? SharesFrom, decimal Income, IReadOnlyList<AllocationResponse> Categories, DateOnly? BudgetStartsOn);

/// <summary>
/// A category's share of the month's income, from 0 to 1 (0.35 = 35 %). <see cref="Archived"/> is a flag, not a
/// moment like the category tree's: here it only says the share can be kept or dropped to 0, not changed.
/// <see cref="Color"/> is the category's ("#RRGGBB", #91), for its dot and its part of the month's bar.
/// </summary>
public sealed record AllocationResponse(Guid CategoryId, string Name, bool Archived, decimal Share, string Color);

/// <summary>A month's shares, all of them: saving replaces the month's own shares (a category left out gets 0).</summary>
public sealed record AllocationMonthRequest(IReadOnlyList<AllocationRequest>? Shares);

/// <summary>One category's share, from 0 to 1.</summary>
public sealed record AllocationRequest(Guid? CategoryId, decimal? Share);
