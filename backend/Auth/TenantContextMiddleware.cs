using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Personalities.Api.Models;

namespace Personalities.Api.Auth;

/// <summary>
/// Resolves the effective tenant after authorization. X-Tenant-Id is honoured only for tenants:impersonate
/// holders, and never on /api/auth/* or anonymous endpoints, so a stale selection cannot break the session.
/// </summary>
public class TenantContextMiddleware
{
    public const string TenantHeader = "X-Tenant-Id";

    private readonly RequestDelegate _next;

    public TenantContextMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, CurrentUserContext currentUser, SessionValidator sessions)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated == true)
        {
            string tenantId;
            if (user.HasClaim(AppClaims.Permission, Permissions.TenantsImpersonate))
            {
                tenantId = ReadTenantHeader(context);
                if (tenantId != SystemTenant.Id &&
                    await sessions.GetTenantAsync(tenantId, context.RequestAborted) == null)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    await context.Response.WriteAsJsonAsync(new ApiError("Tenant not found.", "tenant_not_found"));
                    return;
                }
            }
            else
            {
                // SessionValidator already rejected non-god tokens without a tenant.
                tenantId = user.FindFirstValue(AppClaims.TenantId)!;
            }

            currentUser.Set(user, tenantId);
        }

        await _next(context);
    }

    private static string ReadTenantHeader(HttpContext context)
    {
        var ignoreHeader = context.Request.Path.StartsWithSegments("/api/auth") ||
                           context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null;
        var value = ignoreHeader ? null : context.Request.Headers[TenantHeader].ToString().Trim();
        return string.IsNullOrEmpty(value) ? SystemTenant.Id : value;
    }
}
