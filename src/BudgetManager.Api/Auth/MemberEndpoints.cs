using System.Security.Claims;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Auth;

/// <summary>
/// Member and device management (D15, #14 part 3). Everything here needs a signed-in device; the service's refusals
/// become problem responses in <see cref="Hosting.ErrorResponses"/>.
/// </summary>
public static class MemberEndpoints
{
    public const string AdminPolicy = "admin";

    public static IEndpointRouteBuilder MapMemberEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/me/devices", MyDevicesAsync);
        app.MapGet("/members/names", NamesAsync); // everyone: names for the screens, no roles or devices (not Familia's list)
        app.MapPut("/me/color", SetMyColorAsync); // everyone: their own colour (#91), never another member's

        var admin = app.MapGroup("/").RequireAuthorization(AdminPolicy);
        admin.MapGet("/members", ListMembersAsync);
        admin.MapPost("/members", AddMemberAsync);
        admin.MapPost("/members/{memberId:guid}/pairing-codes", IssueCodeAsync);
        admin.MapPost("/members/{memberId:guid}/deactivate", DeactivateAsync);
        admin.MapPost("/members/{memberId:guid}/role", ChangeRoleAsync);
        admin.MapPut("/members/{memberId:guid}/color", SetMemberColorAsync); // any active member's, from Familia (#91)
        admin.MapPost("/devices/{deviceId:guid}/revoke", RevokeAsync);
        return app;
    }

    private static async Task<Ok<IReadOnlyList<DeviceResponse>>> MyDevicesAsync(ClaimsPrincipal user, MemberAdministration members, CancellationToken cancellationToken) =>
        TypedResults.Ok(await members.ListDevicesAsync(MemberId(user), cancellationToken));

    private static async Task<Ok<IReadOnlyList<FamilyMemberResponse>>> NamesAsync(MemberAdministration members, CancellationToken cancellationToken) =>
        TypedResults.Ok(await members.ListFamilyAsync(cancellationToken));

    private static async Task<NoContent> SetMyColorAsync(
        MemberColorRequest request, ClaimsPrincipal user, MemberAdministration members, CancellationToken cancellationToken)
    {
        await members.SetOwnColorAsync(MemberId(user), request.Color, cancellationToken); // a colour not in the palette: 400
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> SetMemberColorAsync(
        Guid memberId, MemberColorRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        await members.SetMemberColorAsync(memberId, request.Color, MemberId(user), DeviceId(user), cancellationToken);
        audit.MemberColorSet(MemberId(user), DeviceId(user), memberId);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<IReadOnlyList<MemberResponse>>> ListMembersAsync(MemberAdministration members, CancellationToken cancellationToken) =>
        TypedResults.Ok(await members.ListMembersAsync(cancellationToken));

    private static async Task<Created<PairingCodeResponse>> AddMemberAsync(
        AddMemberRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        var issued = await members.AddMemberAsync(request.DisplayName, MemberId(user), DeviceId(user), cancellationToken);
        audit.MemberAdded(MemberId(user), DeviceId(user), issued.MemberId);
        return TypedResults.Created((string?)null, Code(issued));
    }

    private static async Task<Ok<PairingCodeResponse>> IssueCodeAsync(
        Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        var issued = await members.IssueCodeForMemberAsync(memberId, MemberId(user), DeviceId(user), cancellationToken);
        audit.PairingCodeIssued(MemberId(user), DeviceId(user), memberId);
        return TypedResults.Ok(Code(issued));
    }

    private static async Task<NoContent> DeactivateAsync(
        Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        await members.DeactivateMemberAsync(memberId, MemberId(user), DeviceId(user), cancellationToken);
        audit.MemberDeactivated(MemberId(user), DeviceId(user), memberId);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ValidationProblem>> ChangeRoleAsync(
        Guid memberId, ChangeRoleRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        // An unknown role never gets here: reading the body refuses it (400). Missing is checked here.
        if (request.Role is not { } role)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["The role must be 'admin' or 'member'."] });
        }

        if (await members.SetRoleAsync(memberId, role, MemberId(user), DeviceId(user), cancellationToken))
        {
            audit.RoleChanged(MemberId(user), DeviceId(user), memberId, role);
        }

        return TypedResults.NoContent();
    }

    private static async Task<NoContent> RevokeAsync(
        Guid deviceId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken)
    {
        await members.RevokeDeviceAsync(deviceId, MemberId(user), DeviceId(user), cancellationToken);
        audit.DeviceRevoked(MemberId(user), DeviceId(user), deviceId);
        return TypedResults.NoContent();
    }

    private static PairingCodeResponse Code(IssuedPairingCode issued) => new(issued.MemberId, issued.Code, issued.ExpiresAt);

    // The access token was validated (and its device and member checked) before any of these run.
    private static Guid MemberId(ClaimsPrincipal user) => AccessTokens.MemberId(user);

    private static Guid DeviceId(ClaimsPrincipal user) => AccessTokens.DeviceId(user);
}
