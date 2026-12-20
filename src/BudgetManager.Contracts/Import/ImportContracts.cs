using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Contracts.Import;

/// <summary>
/// The spreadsheet history to import (#27): the request the local reader (BudgetManager.Import) writes to a file and
/// the admin tool's <c>import</c> command carries out. Not sent over HTTP, but the same kind of contract: a wire format
/// two programs share, carrying only plain values. It holds real names and amounts, so the file is written outside
/// the repository (D12). Like every request, its fields may be missing in a file: the <c>import</c> command checks the shape
/// before anything else, so a hand-edited file fails with a clear message.
/// </summary>
/// <param name="FirstMonth">The first month imported (its first day).</param>
/// <param name="LastMonth">The last month imported (its first day).</param>
/// <param name="Categories">The tree, in the sheet's order, with each category's opening balance.</param>
/// <param name="Income">Income entries.</param>
/// <param name="Allocations">Each month's share per category.</param>
/// <param name="Movements">Each purchase or refund, one per amount in the sheet (a cell like =a+b gives two).</param>
public sealed record ImportRequest(
    DateOnly? FirstMonth, DateOnly? LastMonth, IReadOnlyList<ImportCategoryRequest>? Categories, IReadOnlyList<ImportIncomeRequest>? Income,
    IReadOnlyList<ImportAllocationRequest>? Allocations, IReadOnlyList<ImportMovementRequest>? Movements);

/// <summary>A top-level category, its opening balance (what it had when the budget starts) and its concepts.</summary>
public sealed record ImportCategoryRequest(string? Name, decimal? OpeningBalance, IReadOnlyList<ImportConceptRequest>? Concepts);

/// <summary>A concept and its rubros' names.</summary>
public sealed record ImportConceptRequest(string? Name, IReadOnlyList<string>? Rubros);

/// <summary>An income entry: the earner as their member name in the app (null: the household), kind, day and amount.</summary>
public sealed record ImportIncomeRequest(string? Earner, IncomeKind? Kind, DateOnly? ReceivedOn, decimal? Amount);

/// <summary>A category's share of a month's income, from 0 to 1.</summary>
public sealed record ImportAllocationRequest(DateOnly? Month, string? Category, decimal? Share);

/// <summary>A purchase (positive) or refund (negative), named by its place in the tree.</summary>
public sealed record ImportMovementRequest(string? Category, string? Concept, string? Rubro, DateOnly? OccurredOn, decimal? Amount);
