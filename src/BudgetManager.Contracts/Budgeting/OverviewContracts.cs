using BudgetManager.Domain.Categories;

namespace BudgetManager.Contracts.Budgeting;

/// <summary>
/// The monthly view (#26): the month's income and, per top-level category, its target, what it brought from the
/// month before, what was available, spent and is left (D14: continuous carry-over). The budget starts at the first
/// month with saved shares (<see cref="BudgetStartsOn"/>, null when none is saved yet): before it there is nothing to
/// carry, and <see cref="Categories"/> is empty. The categories are the active ones in the family's order (from the
/// first month each holds anything: an opening balance, a share or movements), then any archived one that still has a
/// balance or had movements in this month.
/// </summary>
public sealed record MonthOverviewResponse(DateOnly Month, DateOnly? BudgetStartsOn, decimal Income, IReadOnlyList<CategoryOverviewResponse> Categories);

/// <summary>
/// A top-level category's month: its share in force and target (income × share, to the cent), what it brought from
/// the month before (<see cref="CarryIn"/>: its opening balance in the first month), <see cref="Available"/> (target
/// plus carry-in), <see cref="Spent"/> (net of refunds) and <see cref="Remaining"/> (available minus spent, carried
/// to the next month; negative when overspent). <see cref="Concepts"/> lists where it was spent this month: the
/// concepts and rubros with movements in it, in the family's order. <see cref="Color"/> and <see cref="Kind"/>
/// are the category's own (#91): how Inicio colours it, and what its money is for.
/// </summary>
public sealed record CategoryOverviewResponse(
    Guid CategoryId, string Name, bool Archived, decimal Share, decimal Target, decimal CarryIn, decimal Available, decimal Spent, decimal Remaining,
    IReadOnlyList<ConceptSpentResponse> Concepts, string Color, CategoryKind Kind);

/// <summary>
/// What was spent in a concept this month, and in each of its rubros that had movements; whether it is archived (#155),
/// so a look-alike made after it can be told apart.
/// </summary>
public sealed record ConceptSpentResponse(Guid ConceptId, string Name, bool Archived, decimal Spent, IReadOnlyList<RubroSpentResponse> Rubros);

/// <summary>What was spent in a rubro this month, net of refunds, and whether it is archived (#155).</summary>
public sealed record RubroSpentResponse(Guid RubroId, string Name, bool Archived, decimal Spent);
