namespace Personalities.Api.Auth;

public static class Roles
{
    public const string God = "god";
    public const string Manager = "manager";
    public const string User = "user";
}

/// <summary>
/// Permission strings carried as JWT "perm" claims. Endpoints require permissions, never role names.
/// </summary>
public static class Permissions
{
    public const string TenantsManage = "tenants:manage";
    public const string TenantsImpersonate = "tenants:impersonate";
    public const string PackagesPublish = "packages:publish";
    public const string SystemLlmConfig = "system:llm-config";
    /// <summary>See how a persona is compiled: its synthesized profile and system prompt.</summary>
    public const string PersonasInspect = "personas:inspect";
    public const string PackagesToggle = "packages:toggle";
    public const string UsersManage = "users:manage";
    public const string PersonasRead = "personas:read";
    public const string PersonasWrite = "personas:write";
    public const string PersonasClone = "personas:clone";
    public const string ChatUse = "chat:use";
    public const string ArenaUse = "arena:use";
    public const string DashboardRead = "dashboard:read";
    public const string MemoriesManage = "memories:manage";

    /// <summary>Can never be granted to a non-god user.</summary>
    public static readonly IReadOnlySet<string> GodOnly = new HashSet<string>
    {
        TenantsManage, TenantsImpersonate, PackagesPublish, SystemLlmConfig, PersonasInspect
    };

    private static readonly IReadOnlySet<string> ManagerPermissions = new HashSet<string>
    {
        PackagesToggle, UsersManage, PersonasRead, PersonasWrite, PersonasClone,
        ChatUse, ArenaUse, DashboardRead, MemoriesManage
    };

    private static readonly IReadOnlySet<string> UserPermissions = new HashSet<string>
    {
        PersonasRead, ChatUse, ArenaUse
    };

    // The manager set is every permission that is not god-only.
    public static readonly IReadOnlySet<string> All = GodOnly.Union(ManagerPermissions).ToHashSet();

    /// <summary>True for permissions that a user of a tenant can be given or denied individually.</summary>
    public static bool IsGrantable(string? permission) =>
        permission != null && All.Contains(permission) && !GodOnly.Contains(permission);

    /// <summary>Effective permissions of a user, sorted. Unknown roles get none; unknown strings are dropped.</summary>
    public static IReadOnlyList<string> Resolve(string role, IEnumerable<string>? extra, IEnumerable<string>? revoked)
    {
        if (role == Roles.God)
        {
            return All.Order(StringComparer.Ordinal).ToList();
        }

        IReadOnlySet<string>? rolePermissions = role switch
        {
            Roles.Manager => ManagerPermissions,
            Roles.User => UserPermissions,
            _ => null
        };
        if (rolePermissions == null)
        {
            return [];
        }

        return rolePermissions
            .Union((extra ?? []).Where(IsGrantable))
            .Except(revoked ?? [])
            .Order(StringComparer.Ordinal)
            .ToList();
    }
}

public static class AuthorizationExtensions
{
    /// <summary>Requires a permission claim. Each permission has a policy of the same name (see AuthSetup).</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
        => builder.RequireAuthorization(permission);
}
