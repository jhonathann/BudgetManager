using BudgetManager.Infrastructure;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace BudgetManager.Api.Auth;

public static class Authentication
{
    public const string AccessTokenKeySetting = "Auth:AccessTokenKey";

    /// <summary>
    /// Bearer access tokens, and every endpoint requires one unless it says otherwise (D15). Fails fast
    /// without a valid <c>Auth:AccessTokenKey</c>.
    /// </summary>
    public static IServiceCollection AddBudgetAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var key = new SymmetricSecurityKey(ServiceRegistration.ReadKey(configuration, AccessTokenKeySetting));

        services.AddSingleton(provider => new AccessTokens(key, provider.GetRequiredService<TimeProvider>()));
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = AccessTokens.Issuer,
                ValidAudience = AccessTokens.Audience,
                IssuerSigningKey = key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = AccessTokens.MemberIdClaim,
                RoleClaimType = AccessTokens.RoleClaim,
            };
            options.Events = new JwtBearerEvents { OnTokenValidated = RejectInactiveDevicesAsync };
        });
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(MemberEndpoints.AdminPolicy, policy => policy.RequireRole("admin"));
        return services;
    }

    /// <summary>
    /// A valid signature isn't enough: the device must still be paired and its member active. This makes
    /// revoking a device or deactivating a member take effect immediately, not when the token expires.
    /// </summary>
    internal static async Task RejectInactiveDevicesAsync(TokenValidatedContext context)
    {
        // Principal is always set once a token has been validated (this event runs only then).
        if (!Guid.TryParse(context.Principal!.FindFirst(AccessTokens.DeviceIdClaim)?.Value, out var deviceId))
        {
            context.Fail("The access token has no device.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<BudgetDbContext>();
        var active = await db.Devices.AnyAsync(
            d => d.Id == deviceId && d.RevokedAt == null && db.Members.Any(m => m.Id == d.MemberId && m.DeactivatedAt == null),
            context.HttpContext.RequestAborted);
        if (!active)
        {
            context.Fail("The device or its member is no longer active.");
        }
    }
}
