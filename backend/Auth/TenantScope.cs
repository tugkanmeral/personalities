namespace Personalities.Api.Auth;

/// <summary>
/// Whose data a storage call may touch. Every repository method on tenant data takes it as the first argument.
/// Create it once at the start of the request; it stays valid in callbacks that outlive the HttpContext.
/// </summary>
/// <param name="TenantId">The effective tenant.</param>
/// <param name="UserId">The caller.</param>
/// <param name="IsPlatformView">God without a customer tenant selected: sees and edits all global personas.</param>
/// <param name="CanWritePersonas">The caller holds personas:write.</param>
public sealed record TenantScope(string TenantId, string UserId, bool IsPlatformView, bool CanWritePersonas);

public static class TenantScopeExtensions
{
    public static TenantScope ToScope(this ICurrentUserContext user) => new(
        user.EffectiveTenantId, user.UserId, user.IsPlatformContext, user.Has(Permissions.PersonasWrite));
}
