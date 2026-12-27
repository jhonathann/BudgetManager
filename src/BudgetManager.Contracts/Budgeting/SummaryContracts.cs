using BudgetManager.Domain.Categories;

namespace BudgetManager.Contracts.Budgeting;

/// <summary>
/// «Resumen»'s year view (D34, #153): the year's figures month by month, each list holding twelve, January first, from
/// which the screens work out totals, averages and plans. <see cref="Income"/> is what was received each month. The
/// budget starts at the first month with saved shares (<see cref="BudgetStartsOn"/>, null when none is saved yet):
/// the months before it have no target. <see cref="Categories"/> are the ones with a share in force or movements in
/// the year: the active ones in the family's order, then the archived ones.
/// </summary>
public sealed record YearSummaryResponse(int Year, DateOnly? BudgetStartsOn, IReadOnlyList<decimal> Income, IReadOnlyList<CategoryYearResponse> Categories);

/// <summary>
/// A top-level category's year: each month's <see cref="Targets"/> (that month's income × the share in force, to the
/// cent, without what was carried from before: D34), <see cref="Spent"/> (net of refunds, by each rubro's current
/// place in the tree) and <see cref="Remaining"/> (what it had left at the month's end, carried on, D14: as Inicio's;
/// 0 before the budget starts), and its concepts with movements in the year, in the family's order.
/// <see cref="Color"/> and <see cref="Kind"/> are the category's own (#91).
/// </summary>
public sealed record CategoryYearResponse(
    Guid CategoryId, string Name, bool Archived, string Color, CategoryKind Kind,
    IReadOnlyList<decimal> Targets, IReadOnlyList<decimal> Spent, IReadOnlyList<ConceptYearResponse> Concepts,
    IReadOnlyList<decimal> Remaining);

/// <summary>What a concept spent each month of the year, and each of its rubros with movements in it, in the family's order.</summary>
public sealed record ConceptYearResponse(Guid ConceptId, string Name, bool Archived, IReadOnlyList<decimal> Spent, IReadOnlyList<RubroYearResponse> Rubros);

/// <summary>What a rubro spent each month of the year, net of refunds.</summary>
public sealed record RubroYearResponse(Guid RubroId, string Name, bool Archived, IReadOnlyList<decimal> Spent);
