using System.Text.RegularExpressions;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <param name="Permission">Null when the route needs a login only.</param>
/// <param name="Roles">Who may call it by default, written down here and not derived from the product.</param>
public sealed record ApiRoute(string Method, string Path, string? Permission, params string[] Roles)
{
    /// <summary>A call that changes nothing: the ids do not exist and the body is empty.</summary>
    public Task<ApiResult> CallAsync(ApiClient client, string? token) => client.SendAsync(
        new HttpMethod(Method),
        Regex.Replace(Path, @"\{[^}]+\}", "no-such-id"),
        Method is "POST" or "PUT" ? new { } : null,
        token);

    public override string ToString() => $"{Method} {Path}";
}

/// <summary>The route table of the specification. A new route must be added here, with its permission.</summary>
public static class ApiRoutes
{
    private static readonly string[] Everybody = [Roles.User, Roles.Manager, Roles.God];
    private static readonly string[] Managers = [Roles.Manager, Roles.God];
    private static readonly string[] OnlyGod = [Roles.God];

    public static readonly IReadOnlyList<ApiRoute> All =
    [
        new("GET", "/api/status", null, Everybody),
        new("GET", "/api/dashboard/demographics", Permissions.DashboardRead, Managers),
        new("GET", "/api/dashboard/token-usage", Permissions.DashboardRead, Managers),

        new("GET", "/api/factors/catalog", Permissions.PersonasWrite, Managers),
        new("POST", "/api/personas/preview-compile", Permissions.PersonasInspect, OnlyGod),
        new("GET", "/api/personas", Permissions.PersonasRead, Everybody),
        new("GET", "/api/personas/{id}", Permissions.PersonasRead, Everybody),
        new("POST", "/api/personas", Permissions.PersonasWrite, Managers),
        new("DELETE", "/api/personas/{id}", Permissions.PersonasWrite, Managers),
        new("POST", "/api/personas/{id}/clone", Permissions.PersonasClone, Managers),
        new("DELETE", "/api/personas/{personaId}/memories/{factId}", Permissions.PersonasRead, Everybody),

        new("POST", "/api/arena/ask", Permissions.ArenaUse, Everybody),
        new("GET", "/api/chat/sessions", Permissions.ChatUse, Everybody),
        new("POST", "/api/chat/sessions", Permissions.ChatUse, Everybody),
        new("GET", "/api/chat/sessions/{id}", Permissions.ChatUse, Everybody),
        new("DELETE", "/api/chat/sessions/{id}", Permissions.ChatUse, Everybody),
        new("GET", "/api/chat/sessions/{id}/messages", Permissions.ChatUse, Everybody),
        new("POST", "/api/chat/sessions/{id}/messages", Permissions.ChatUse, Everybody),
        new("POST", "/api/chat/sessions/{id}/compact", Permissions.ChatUse, Everybody),

        new("GET", "/api/tenants", Permissions.TenantsManage, OnlyGod),
        new("POST", "/api/tenants", Permissions.TenantsManage, OnlyGod),
        new("PUT", "/api/tenants/{id}", Permissions.TenantsManage, OnlyGod),
        new("PUT", "/api/tenants/{id}/allowed-packages", Permissions.TenantsManage, OnlyGod),
        new("POST", "/api/tenants/{id}/managers", Permissions.TenantsManage, OnlyGod),

        new("GET", "/api/users", Permissions.UsersManage, Managers),
        new("POST", "/api/users", Permissions.UsersManage, Managers),
        new("PUT", "/api/users/{id}", Permissions.UsersManage, Managers),
        new("DELETE", "/api/users/{id}", Permissions.UsersManage, Managers),
        new("POST", "/api/users/{id}/reset-password", Permissions.UsersManage, Managers),

        new("GET", "/api/packages", Permissions.PackagesPublish, OnlyGod),
        new("POST", "/api/packages", Permissions.PackagesPublish, OnlyGod),
        new("PUT", "/api/packages/{key}", Permissions.PackagesPublish, OnlyGod),
        new("PUT", "/api/packages/{key}/publish", Permissions.PackagesPublish, OnlyGod),
        new("GET", "/api/tenant/packages", Permissions.PackagesToggle, Managers),
        new("PUT", "/api/tenant/packages/{key}", Permissions.PackagesToggle, Managers)
    ];

    /// <summary>Not covered by a permission: public, or about the caller's own session.</summary>
    public static readonly IReadOnlyList<string> WithoutPermission =
    [
        "GET /api/health", "GET /api/status", "GET /api/auth/me", "POST /api/auth/change-password",
        "POST /api/auth/login", "POST /api/auth/logout", "POST /api/auth/refresh"
    ];
}
