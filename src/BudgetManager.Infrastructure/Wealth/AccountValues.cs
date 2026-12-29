using BudgetManager.Domain.Accounts;

namespace BudgetManager.Infrastructure.Wealth;

/// <summary>What an account is added or edited with (the request, its kind given).</summary>
public sealed record AccountValues(
    string? Name, AccountKind Kind, string? Institution, Guid? OwnerMemberId, bool FollowsReturn, decimal? FixedMonthlyContribution);
