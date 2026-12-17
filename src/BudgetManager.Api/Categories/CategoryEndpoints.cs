using BudgetManager.Api.Auth;
using BudgetManager.Contracts.Categories;
using BudgetManager.Infrastructure.Categories;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Categories;

/// <summary>
/// The category tree (D17, #20): everyone signed in reads it; only admins change it. The service's refusals
/// become problem responses in <see cref="Hosting.ErrorResponses"/>; these handlers check only the request's shape.
/// </summary>
public static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/categories", ListAsync);

        var admin = app.MapGroup("/").RequireAuthorization(MemberEndpoints.AdminPolicy);
        admin.MapPost("/categories", AddCategoryAsync);
        admin.MapPut("/categories/order", ReorderCategoriesAsync);
        admin.MapPut("/categories/{id:guid}", UpdateCategoryAsync);
        admin.MapPost("/categories/{id:guid}/archive", (Guid id, CategoryTree tree, CancellationToken ct) => DoneAsync(tree.ArchiveCategoryAsync(id, ct)));
        admin.MapPost("/categories/{id:guid}/restore", (Guid id, CategoryTree tree, CancellationToken ct) => DoneAsync(tree.RestoreCategoryAsync(id, ct)));

        admin.MapPost("/categories/{id:guid}/concepts", AddConceptAsync);
        admin.MapPut("/categories/{id:guid}/concepts/order", ReorderConceptsAsync);
        admin.MapPut("/concepts/{id:guid}", UpdateConceptAsync);
        admin.MapPost("/concepts/{id:guid}/archive", (Guid id, CategoryTree tree, CancellationToken ct) => DoneAsync(tree.ArchiveConceptAsync(id, ct)));
        admin.MapPost("/concepts/{id:guid}/restore", (Guid id, CategoryTree tree, CancellationToken ct) => DoneAsync(tree.RestoreConceptAsync(id, ct)));

        admin.MapPost("/concepts/{id:guid}/rubros", AddRubroAsync);
        admin.MapPut("/concepts/{id:guid}/rubros/order", ReorderRubrosAsync);
        admin.MapPut("/rubros/{id:guid}", UpdateRubroAsync);
        admin.MapPost("/rubros/{id:guid}/archive", (Guid id, CategoryTree tree, CancellationToken ct) => DoneAsync(tree.ArchiveRubroAsync(id, ct)));
        admin.MapPost("/rubros/{id:guid}/restore", (Guid id, CategoryTree tree, CancellationToken ct) => DoneAsync(tree.RestoreRubroAsync(id, ct)));
        return app;
    }

    /// <summary>The tree, active items only; <c>?archived=true</c> includes archived ones (to restore them).</summary>
    private static async Task<Ok<IReadOnlyList<CategoryResponse>>> ListAsync(CategoryTree tree, CancellationToken cancellationToken, bool archived = false) =>
        TypedResults.Ok(await tree.ListAsync(archived, cancellationToken));

    private static async Task<Results<Created<CategoryResponse>, ValidationProblem>> AddCategoryAsync(
        CategoryRequest request, CategoryTree tree, CancellationToken cancellationToken)
    {
        if (request.OpeningBalance is not { } balance)
        {
            return Missing("openingBalance", "The opening balance is required (0 for a new category).");
        }

        return TypedResults.Created((string?)null, await tree.AddCategoryAsync(request.Name, balance, cancellationToken));
    }

    private static async Task<Results<NoContent, ValidationProblem>> UpdateCategoryAsync(
        Guid id, CategoryRequest request, CategoryTree tree, CancellationToken cancellationToken)
    {
        if (request.OpeningBalance is not { } balance)
        {
            return Missing("openingBalance", "The opening balance is required.");
        }

        await tree.UpdateCategoryAsync(id, request.Name, balance, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ValidationProblem>> ReorderCategoriesAsync(
        TreeOrderRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.Ids is not { } ids ? MissingIds() : await DoneAsync(tree.ReorderCategoriesAsync(ids, cancellationToken));

    private static async Task<Created<ConceptResponse>> AddConceptAsync(
        Guid id, AddTreeItemRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        TypedResults.Created((string?)null, await tree.AddConceptAsync(id, request.Name, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> UpdateConceptAsync(
        Guid id, ConceptRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.CategoryId is not { } categoryId
            ? Missing("categoryId", "The category is required (the concept's own, to only rename it).")
            : await DoneAsync(tree.UpdateConceptAsync(id, request.Name, categoryId, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> ReorderConceptsAsync(
        Guid id, TreeOrderRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.Ids is not { } ids ? MissingIds() : await DoneAsync(tree.ReorderConceptsAsync(id, ids, cancellationToken));

    private static async Task<Created<RubroResponse>> AddRubroAsync(
        Guid id, AddTreeItemRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        TypedResults.Created((string?)null, await tree.AddRubroAsync(id, request.Name, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> UpdateRubroAsync(
        Guid id, RubroRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.ConceptId is not { } conceptId
            ? Missing("conceptId", "The concept is required (the rubro's own, to only rename it).")
            : await DoneAsync(tree.UpdateRubroAsync(id, request.Name, conceptId, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> ReorderRubrosAsync(
        Guid id, TreeOrderRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.Ids is not { } ids ? MissingIds() : await DoneAsync(tree.ReorderRubrosAsync(id, ids, cancellationToken));

    private static async Task<NoContent> DoneAsync(Task change)
    {
        await change;
        return TypedResults.NoContent();
    }

    private static ValidationProblem MissingIds() => Missing("ids", "The new order is required: every active item, once.");

    private static ValidationProblem Missing(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
