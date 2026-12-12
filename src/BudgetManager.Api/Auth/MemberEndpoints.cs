using System.Security.Claims;
using BudgetManager.Contracts.Auth;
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
        admin.MapPost("/devices/{deviceId:guid}/revoke", RevokeAsync);
        return app;
    }

    private static async Task<Ok<IReadOnlyList<DeviceResponse>>> MyDevicesAsync(ClaimsPrincipal user, MemberAdministration members, CancellationToken cancellationToken)
    {
        var devices = await members.ListDevicesAsync(MemberId(user), cancellationToken);
        return TypedResults.Ok<IReadOnlyList<DeviceResponse>>([.. devices.Select(Response)]);
    }

    private static async Task<Ok<IReadOnlyList<MemberResponse>>> ListMembersAsync(MemberAdministration members, CancellationToken cancellationToken)
    {
        var response = new List<MemberResponse>();
        foreach (var m in await members.ListMembersAsync(cancellationToken))
        {
            var devices = new List<DeviceResponse>(m.Devices.Count);
            foreach (var d in m.Devices)
            {
                devices.Add(Response(d));
            }

            response.Add(new MemberResponse(m.Id, m.DisplayName, m.Role, m.DeactivatedAt, devices));
        }

        return TypedResults.Ok<IReadOnlyList<MemberResponse>>(response);
    }

    private static async Task<Results<Created<PairingCodeResponse>, ValidationProblem, ProblemHttpResult>> AddMemberAsync(
        AddMemberRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, HttpContext http, CancellationToken cancellationToken)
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
            return TypedResults.Created((string?)null, Code(http, issued));
        }
        catch (MemberAdministrationException refusal)
        {
            return Refused(refusal);
        }
    }

    private static async Task<Results<Ok<PairingCodeResponse>, ProblemHttpResult>> IssueCodeAsync(
        Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var issued = await members.IssueCodeForMemberAsync(memberId, MemberId(user), DeviceId(user), cancellationToken);
            audit.PairingCodeIssued(MemberId(user), DeviceId(user), memberId);
            return TypedResults.Ok(Code(http, issued));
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
            await members.DeactivateMemberAsync(memberId, MemberId(user), cancellationToken);
            audit.MemberDeactivated(MemberId(user), DeviceId(user), memberId);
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
            await members.RevokeDeviceAsync(deviceId, DeviceId(user), cancellationToken);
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

    /// <summary>A pairing code is a secret: never cached.</summary>
    private static PairingCodeResponse Code(HttpContext http, IssuedPairingCode issued)
    {
        http.Response.Headers.CacheControl = "no-store";
        return new PairingCodeResponse(issued.MemberId, issued.Code, issued.ExpiresAt);
    }

    private static DeviceResponse Response(DeviceOverview d) =>
        new(d.Id, d.Name, d.Platform, d.CreatedAt, d.LastSeenAt, d.RevokedAt, d.RevokedReason, d.RepeatedSignInAt, d.PairedByDeviceId);

    // The access token was validated (and its device and member checked) before any of these run.
    private static Guid MemberId(ClaimsPrincipal user) => Guid.Parse(user.FindFirst(AccessTokens.MemberIdClaim)!.Value);

    private static Guid DeviceId(ClaimsPrincipal user) => Guid.Parse(user.FindFirst(AccessTokens.DeviceIdClaim)!.Value);
}
