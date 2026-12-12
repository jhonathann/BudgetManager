using System.Security.Claims;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;

namespace BudgetManager.Api.Auth;

/// <summary>Adding a member: their name.</summary>
public sealed record AddMemberRequest(string? DisplayName);

/// <summary>A one-time pairing code for a member's device (the app can also show it as a QR code).</summary>
public sealed record PairingCodeResponse(Guid MemberId, string Code, DateTimeOffset ExpiresAt);

/// <summary>A device as the Devices view shows it. Enum values are snake_case text, like in the database.</summary>
public sealed record DeviceResponse(
    Guid Id,
    string Name,
    string Platform,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt,
    string? RevokedReason,
    DateTimeOffset? RepeatedSignInAt,
    Guid? PairedByDeviceId);

/// <summary>A family member and their devices.</summary>
public sealed record MemberResponse(Guid Id, string DisplayName, string Role, DateTimeOffset? DeactivatedAt, IReadOnlyList<DeviceResponse> Devices);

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

    private static async Task<IResult> MyDevicesAsync(ClaimsPrincipal user, MemberAdministration members, CancellationToken cancellationToken) =>
        Results.Ok((await members.ListDevicesAsync(MemberId(user), cancellationToken)).Select(Response));

    private static async Task<IResult> ListMembersAsync(MemberAdministration members, CancellationToken cancellationToken)
    {
        var response = new List<MemberResponse>();
        foreach (var m in await members.ListMembersAsync(cancellationToken))
        {
            var devices = new List<DeviceResponse>(m.Devices.Count);
            foreach (var d in m.Devices)
            {
                devices.Add(Response(d));
            }

            response.Add(new MemberResponse(m.Id, m.DisplayName, Snake(m.Role), m.DeactivatedAt, devices));
        }

        return Results.Ok(response);
    }

    private static Task<IResult> AddMemberAsync(AddMemberRequest request, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, HttpContext http, CancellationToken cancellationToken)
    {
        var name = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MemberAdministration.MaxNameLength)
        {
            return Task.FromResult(Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["displayName"] = [$"A member name needs 1 to {MemberAdministration.MaxNameLength} characters."],
            }));
        }

        return RunAsync(async () =>
        {
            var issued = await members.AddMemberAsync(name, MemberId(user), DeviceId(user), cancellationToken);
            audit.MemberAdded(MemberId(user), DeviceId(user), issued.MemberId);
            return CodeResult(http, issued, StatusCodes.Status201Created);
        });
    }

    private static Task<IResult> IssueCodeAsync(Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, HttpContext http, CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            var issued = await members.IssueCodeForMemberAsync(memberId, MemberId(user), DeviceId(user), cancellationToken);
            audit.PairingCodeIssued(MemberId(user), DeviceId(user), memberId);
            return CodeResult(http, issued, StatusCodes.Status200OK);
        });

    private static Task<IResult> DeactivateAsync(Guid memberId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            await members.DeactivateMemberAsync(memberId, MemberId(user), cancellationToken);
            audit.MemberDeactivated(MemberId(user), DeviceId(user), memberId);
            return Results.NoContent();
        });

    private static Task<IResult> RevokeAsync(Guid deviceId, ClaimsPrincipal user, MemberAdministration members, AdminAudit audit, CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            await members.RevokeDeviceAsync(deviceId, DeviceId(user), cancellationToken);
            audit.DeviceRevoked(MemberId(user), DeviceId(user), deviceId);
            return Results.NoContent();
        });

    /// <summary>Turns refusals into problem responses: 404 for unknown members or devices, 409 for the rest.</summary>
    private static async Task<IResult> RunAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (MemberNotFoundException notFound)
        {
            return Results.Problem(title: notFound.Message, statusCode: StatusCodes.Status404NotFound);
        }
        catch (MemberAdministrationException refusal)
        {
            return Results.Problem(title: refusal.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static IResult CodeResult(HttpContext http, IssuedPairingCode issued, int statusCode)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Json(new PairingCodeResponse(issued.MemberId, issued.Code, issued.ExpiresAt), statusCode: statusCode);
    }

    private static DeviceResponse Response(DeviceOverview d) =>
        new(d.Id, d.Name, Snake(d.Platform), d.CreatedAt, d.LastSeenAt, d.RevokedAt, d.RevokedReason is { } reason ? Snake(reason) : null, d.RepeatedSignInAt, d.PairedByDeviceId);

    private static string Snake<TEnum>(TEnum value)
        where TEnum : struct, Enum => EnumColumns.ToSnakeCase(value.ToString());

    // The access token was validated (and its device and member checked) before any of these run.
    private static Guid MemberId(ClaimsPrincipal user) => Guid.Parse(user.FindFirst(AccessTokens.MemberIdClaim)!.Value);

    private static Guid DeviceId(ClaimsPrincipal user) => Guid.Parse(user.FindFirst(AccessTokens.DeviceIdClaim)!.Value);
}
