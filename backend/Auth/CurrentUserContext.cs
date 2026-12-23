using System.Security.Claims;
using Personalities.Api.Models;

namespace Personalities.Api.Auth;

/// <summary>
/// The authenticated caller and the tenant the request operates on. This is the only source of the tenant id
/// for storage queries; never take it from a header, route or body.
/// </summary>
public interface ICurrentUserContext
{
    bool IsAuthenticated { get; }
    string UserId { get; }
    string Role { get; }
    bool IsGod { get; }

    /// <summary>The tenant the user belongs to; null for god.</summary>
    string? HomeTenantId { get; }

    bool Has(string permission);

    /// <summary>Throws if the request has no authenticated user.</summary>
    string EffectiveTenantId { get; }

    /// <summary>God without a customer tenant selected. A manager of the system tenant is not in platform context.</summary>
    bool IsPlatformContext { get; }
}

/// <summary>Scoped; filled once per request by TenantContextMiddleware.</summary>
public class CurrentUserContext : ICurrentUserContext
{
    private ClaimsPrincipal? _user;
    private string? _effectiveTenantId;

    public bool IsAuthenticated => _user != null;
    public string UserId => RequireUser().FindFirstValue(AppClaims.Subject)!;
    public string Role => RequireUser().FindFirstValue(AppClaims.Role) ?? string.Empty;
    public bool IsGod => _user != null && Role == Roles.God;
    public string? HomeTenantId => RequireUser().FindFirstValue(AppClaims.TenantId);

    public string EffectiveTenantId => _effectiveTenantId
        ?? throw new InvalidOperationException("The request has no resolved tenant.");

    public bool IsPlatformContext => IsGod && EffectiveTenantId == SystemTenant.Id;

    public bool Has(string permission) => _user?.HasClaim(AppClaims.Permission, permission) ?? false;

    public void Set(ClaimsPrincipal user, string effectiveTenantId)
    {
        _user = user;
        _effectiveTenantId = effectiveTenantId;
    }

    private ClaimsPrincipal RequireUser() => _user
        ?? throw new InvalidOperationException("The request has no authenticated user.");
}
