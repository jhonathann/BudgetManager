using System.Security.Claims;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Infrastructure.Categories;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Categories;

/// <summary>
/// The category tree (D17, #20): everyone signed in reads it; only admins change it. The service's refusals become
/// problem responses in <see cref="Hosting.ErrorResponses"/>; these handlers check only the request's shape.
/// Archiving, restoring and opening-balance changes are written to the admin audit log (they change what the
/// monthly numbers show); renames, moves and reorders aren't.
/// </summary>
public static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/categories", ListAsync);

        var admin = app.MapGroup("/").RequireAuthorization(MemberEndpoints.AdminPolicy);
        admin.MapPost("/categories", AddCategoryAsync);
        admin.MapPut("/categories/order", ReorderCategoriesAsync);
        admin.MapPut("/categories/{categoryId:guid}", UpdateCategoryAsync);
        admin.MapPost("/categories/{categoryId:guid}/archive", ArchiveCategoryAsync);
        admin.MapPost("/categories/{categoryId:guid}/restore", RestoreCategoryAsync);

        admin.MapPost("/categories/{categoryId:guid}/concepts", AddConceptAsync);
        admin.MapPut("/categories/{categoryId:guid}/concepts/order", ReorderConceptsAsync);
        admin.MapPut("/concepts/{conceptId:guid}", UpdateConceptAsync);
        admin.MapPost("/concepts/{conceptId:guid}/archive", ArchiveConceptAsync);
        admin.MapPost("/concepts/{conceptId:guid}/restore", RestoreConceptAsync);

        admin.MapPost("/concepts/{conceptId:guid}/rubros", AddRubroAsync);
        admin.MapPut("/concepts/{conceptId:guid}/rubros/order", ReorderRubrosAsync);
        admin.MapPut("/rubros/{rubroId:guid}", UpdateRubroAsync);
        admin.MapGet("/rubros/{rubroId:guid}/accounts", FeedableAccountsAsync);
        admin.MapPost("/rubros/{rubroId:guid}/archive", ArchiveRubroAsync);
        admin.MapPost("/rubros/{rubroId:guid}/restore", RestoreRubroAsync);
        return app;
    }

    /// <summary>The tree, active items only; <c>?includeArchived=true</c> adds archived ones (to restore them).</summary>
    private static async Task<Ok<IReadOnlyList<CategoryResponse>>> ListAsync(CategoryTree tree, CancellationToken cancellationToken, bool includeArchived = false) =>
        TypedResults.Ok(await tree.ListAsync(includeArchived, cancellationToken));

    // ---- Categories

    private static async Task<Results<Created<CategoryResponse>, ValidationProblem>> AddCategoryAsync(
        CategoryRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.OpeningBalance is not { } balance
            ? Missing(nameof(CategoryRequest.OpeningBalance), "The opening balance is required (0 for a new category).")
            : TypedResults.Created((string?)null, await tree.AddCategoryAsync(
                new(request.Name, balance, request.Color, request.Kind), cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> UpdateCategoryAsync(
        Guid categoryId, CategoryRequest request, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken)
    {
        if (request.OpeningBalance is not { } balance)
        {
            return Missing(nameof(CategoryRequest.OpeningBalance), "The opening balance is required.");
        }

        if (await tree.UpdateCategoryAsync(categoryId, new(request.Name, balance, request.Color, request.Kind), cancellationToken))
        {
            audit.OpeningBalanceSet(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), categoryId);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ValidationProblem>> ReorderCategoriesAsync(
        TreeOrderRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.Ids is not { } ids ? MissingIds() : await DoneAsync(tree.ReorderCategoriesAsync(ids, cancellationToken));

    private static Task<NoContent> ArchiveCategoryAsync(Guid categoryId, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken) =>
        AuditedAsync(tree.ArchiveCategoryAsync(categoryId, cancellationToken), () => audit.Archived(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), "category", categoryId));

    private static Task<NoContent> RestoreCategoryAsync(Guid categoryId, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken) =>
        AuditedAsync(tree.RestoreCategoryAsync(categoryId, cancellationToken), () => audit.Restored(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), "category", categoryId));

    // ---- Concepts

    private static async Task<Created<ConceptResponse>> AddConceptAsync(
        Guid categoryId, AddTreeItemRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        TypedResults.Created((string?)null, await tree.AddConceptAsync(categoryId, request.Name, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> UpdateConceptAsync(
        Guid conceptId, EditConceptRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.CategoryId is not { } categoryId
            ? Missing(nameof(EditConceptRequest.CategoryId), "The category is required (the concept's own, to only rename it).")
            : await DoneAsync(tree.UpdateConceptAsync(conceptId, request.Name, categoryId, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> ReorderConceptsAsync(
        Guid categoryId, TreeOrderRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.Ids is not { } ids ? MissingIds() : await DoneAsync(tree.ReorderConceptsAsync(categoryId, ids, cancellationToken));

    private static Task<NoContent> ArchiveConceptAsync(Guid conceptId, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken) =>
        AuditedAsync(tree.ArchiveConceptAsync(conceptId, cancellationToken), () => audit.Archived(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), "concept", conceptId));

    private static Task<NoContent> RestoreConceptAsync(Guid conceptId, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken) =>
        AuditedAsync(tree.RestoreConceptAsync(conceptId, cancellationToken), () => audit.Restored(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), "concept", conceptId));

    // ---- Rubros

    private static async Task<Created<RubroResponse>> AddRubroAsync(
        Guid conceptId, AddTreeItemRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        TypedResults.Created((string?)null, await tree.AddRubroAsync(conceptId, request.Name, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> UpdateRubroAsync(
        Guid rubroId, EditRubroRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.ConceptId is not { } conceptId
            ? Missing(nameof(EditRubroRequest.ConceptId), "The concept is required (the rubro's own, to only rename it).")
            : await DoneAsync(tree.UpdateRubroAsync(rubroId, request.Name, conceptId, request.FedAccountId, cancellationToken));

    /// <summary>The accounts a savings rubro can feed (#181), for its dialog.</summary>
    private static async Task<Ok<IReadOnlyList<FeedableAccountResponse>>> FeedableAccountsAsync(Guid rubroId, CategoryTree tree, CancellationToken cancellationToken) =>
        TypedResults.Ok(await tree.FeedableAccountsAsync(rubroId, cancellationToken));

    private static async Task<Results<NoContent, ValidationProblem>> ReorderRubrosAsync(
        Guid conceptId, TreeOrderRequest request, CategoryTree tree, CancellationToken cancellationToken) =>
        request.Ids is not { } ids ? MissingIds() : await DoneAsync(tree.ReorderRubrosAsync(conceptId, ids, cancellationToken));

    private static Task<NoContent> ArchiveRubroAsync(Guid rubroId, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken) =>
        AuditedAsync(tree.ArchiveRubroAsync(rubroId, cancellationToken), () => audit.Archived(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), "rubro", rubroId));

    private static Task<NoContent> RestoreRubroAsync(Guid rubroId, ClaimsPrincipal user, CategoryTree tree, AdminAudit audit, CancellationToken cancellationToken) =>
        AuditedAsync(tree.RestoreRubroAsync(rubroId, cancellationToken), () => audit.Restored(AccessTokens.MemberId(user), AccessTokens.DeviceId(user), "rubro", rubroId));

    // ---- Shared

    private static async Task<NoContent> DoneAsync(Task change)
    {
        await change;
        return TypedResults.NoContent();
    }

    /// <summary>Runs an archive or restore and writes the audit line if it changed anything.</summary>
    private static async Task<NoContent> AuditedAsync(Task<bool> change, Action audit)
    {
        if (await change)
        {
            audit();
        }

        return TypedResults.NoContent();
    }

    private static ValidationProblem MissingIds() => Missing(nameof(TreeOrderRequest.Ids), "The new order is required: every active item, once.");

    private static ValidationProblem Missing(string property, string message) =>
        RequestShape.Problem(new Dictionary<string, string> { [property] = message });
}
