using System.Security.Claims;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Auth;

/// <summary>Member and device management (D15, #14 part 3). Everything here needs a signed-in device.</summary>
public static class MemberEndpoints
{
    public const string AdminPolicy = "admin";

    public static IEndpointRouteBuilder MapMemberEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/me/devices", MyDevicesAsync);

        var admin = app.MapGroup("/").RequireAuthorization(AdminPolicy);
        admin.MapGet("/members", ListMembersAsync);
        admin.MapPost("/members", AddMemberAsync);
        admin.MapPost("/members/{memberId:guid}/pairing-codes", IssueCodeAsync);
        admin.MapPost("/members/{memberId:guid}/deactivate", DeactivateAsync);
        admin.MapPost("/members/{memberId:guid}/role", ChangeRoleAsync);
        admin.MapPost("/devices/{deviceId:guid}/revoke", RevokeAsync);
        return app;
    }

    private static async Task<Ok<IReadOnlyList<DeviceResponse>>> MyDevicesAsync(ClaimsPrincipal user, MemberAdministration members, CancellationToken cancellationToken) =>
        TypedResults.Ok(await members.ListDevicesAsync(MemberId(user), cancellationToken));

    private static async Task<Ok<IReadOnlyList<MemberResponse>>> ListMembersAsync(MemberAdministration members, CancellationToken cancellationToken) =>
        TypedResults.Ok(await members.ListMembersAsync(cancellationToken));

    private static async Task<Results<Created<PairingCodeResponse>, ValidationProblem, ProblemHttpResult>> AddMemberAsync(
        AddMemberRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        var name = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MemberAdministration.MaxNameLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["displayName"] = [$"A member name needs 1 to {MemberAdministration.MaxNameLength} characters."],
            });
        }

        try
        {
            var issued = await members.AddMemberAsync(name, MemberId(user), DeviceId(user), cancellationToken);
            audit.MemberAdded(MemberId(user), DeviceId(user), issued.MemberId);
            return TypedResults.Created((string?)null, Code(issued));
        }
        catch (MemberAdministrationException refusal)
        {
            return Refused(refusal);
        }
    }

    private static async Task<Results<Ok<PairingCodeResponse>, ProblemHttpResult>> IssueCodeAsync(
        Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        try
        {
            var issued = await members.IssueCodeForMemberAsync(memberId, MemberId(user), DeviceId(user), cancellationToken);
            audit.PairingCodeIssued(MemberId(user), DeviceId(user), memberId);
            return TypedResults.Ok(Code(issued));
        }
        catch (MemberAdministrationException refusal)
        {
            return Refused(refusal);
        }
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeactivateAsync(
        Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        try
        {
            await members.DeactivateMemberAsync(memberId, MemberId(user), DeviceId(user), cancellationToken);
            audit.MemberDeactivated(MemberId(user), DeviceId(user), memberId);
            return TypedResults.NoContent();
        }
        catch (MemberAdministrationException refusal)
        {
            return Refused(refusal);
        }
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ChangeRoleAsync(
        Guid memberId, ChangeRoleRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        // An unknown role never gets here: reading the body refuses it (400). Missing is checked here.
        if (request.Role is not { } role)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["The role must be 'admin' or 'member'."] });
        }

        try
        {
            if (await members.SetRoleAsync(memberId, role, MemberId(user), DeviceId(user), cancellationToken))
            {
                audit.RoleChanged(MemberId(user), DeviceId(user), memberId, role);
            }

            return TypedResults.NoContent();
        }
        catch (MemberAdministrationException refusal)
        {
            return Refused(refusal);
        }
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeAsync(
        Guid deviceId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        try
        {
            await members.RevokeDeviceAsync(deviceId, MemberId(user), DeviceId(user), cancellationToken);
            audit.DeviceRevoked(MemberId(user), DeviceId(user), deviceId);
            return TypedResults.NoContent();
        }
        catch (MemberAdministrationException refusal)
        {
            return Refused(refusal);
        }
    }

    /// <summary>A refusal as a problem response: 404 for unknown members or devices, 409 for the rest.</summary>
    private static ProblemHttpResult Refused(MemberAdministrationException refusal) =>
        TypedResults.Problem(
            title: refusal.Message,
            statusCode: refusal is MemberNotFoundException ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict);

    private static PairingCodeResponse Code(IssuedPairingCode issued) => new(issued.MemberId, issued.Code, issued.ExpiresAt);

    // The access token was validated (and its device and member checked) before any of these run.
    private static Guid MemberId(ClaimsPrincipal user) => AccessTokens.MemberId(user);

    private static Guid DeviceId(ClaimsPrincipal user) => AccessTokens.DeviceId(user);
}
