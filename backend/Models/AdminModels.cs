namespace Personalities.Api.Models;

// Request fields are nullable so a missing one is reported as an error instead of becoming false, 0 or "".

public record ManagerInput(string? Email, string? DisplayName, string? Password);

/// <param name="AllowedPackageKeys">Null allows every package that is included by default; empty allows none.</param>
public record CreateTenantRequest(
    string? Name,
    string? Slug,
    string? Plan,
    int? MaxUsers,
    int? MaxCustomPersonas,
    List<string?>? AllowedPackageKeys,
    ManagerInput? Manager);

public record UpdateTenantRequest(string? Name, string? Status, string? Plan, int? MaxUsers, int? MaxCustomPersonas);

public record AllowedPackagesRequest(List<string?>? PackageKeys);

public record CreateUserRequest(string? Email, string? DisplayName, string? Password, string? Role);

/// <summary>Null permission lists stay unchanged. Only god may send them.</summary>
public record UpdateUserRequest(
    string? DisplayName,
    string? Role,
    bool? IsActive,
    List<string?>? ExtraPermissions,
    List<string?>? RevokedPermissions);

public record ResetPasswordRequest(string? NewPassword);

public record CreatePackageRequest(
    string? Key,
    string? DisplayName,
    string? Description,
    string? Category,
    bool? IsDefaultIncluded,
    bool? IsPublished);

public record UpdatePackageRequest(string? DisplayName, string? Description, string? Category, bool? IsDefaultIncluded);

public record PublishPackageRequest(bool? Published);

public record TogglePackageRequest(bool? Enabled);

public record TenantDto(
    string Id,
    string Name,
    string Slug,
    string Status,
    string Plan,
    IReadOnlyList<string> AllowedPackageKeys,
    IReadOnlyList<string> EnabledPackageKeys,
    int MaxUsers,
    int MaxCustomPersonas,
    bool IsSystem,
    int UserCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc)
{
    /// <param name="tenant">The stored tenant.</param>
    /// <param name="userCount">Active users, the number MaxUsers limits.</param>
    public static TenantDto From(Tenant tenant, int userCount) => new(
        tenant.Id, tenant.Name, tenant.Slug, tenant.Status, tenant.Plan,
        tenant.AllowedPackageKeys, tenant.EnabledPackageKeys, tenant.MaxUsers, tenant.MaxCustomPersonas,
        tenant.IsSystem, userCount, tenant.CreatedAtUtc, tenant.UpdatedAtUtc);
}

public record TenantUserDto(
    string Id,
    string Email,
    string DisplayName,
    string Role,
    bool IsActive,
    DateTime? LastLoginAtUtc,
    DateTime CreatedAtUtc,
    IReadOnlyList<string> ExtraPermissions,
    IReadOnlyList<string> RevokedPermissions)
{
    public static TenantUserDto From(AppUser user) => new(
        user.Id, user.Email, user.DisplayName, user.Role, user.IsActive, user.LastLoginAtUtc, user.CreatedAtUtc,
        user.ExtraPermissions, user.RevokedPermissions);
}

public record PackageDto(
    string Key,
    string DisplayName,
    string Description,
    string Category,
    bool IsPublished,
    bool IsDefaultIncluded,
    int PersonaCount,
    DateTime UpdatedAtUtc)
{
    public static PackageDto From(PersonaPackage package, int personaCount) => new(
        package.Id, package.DisplayName, package.Description, package.Category, package.IsPublished,
        package.IsDefaultIncluded, personaCount, package.UpdatedAtUtc);
}

/// <summary>A package as the tenant's manager sees it.</summary>
public record TenantPackageDto(
    string Key,
    string DisplayName,
    string Description,
    string Category,
    bool IsPublished,
    bool IsDefaultIncluded,
    int PersonaCount,
    DateTime UpdatedAtUtc,
    bool IsEnabled)
{
    public static TenantPackageDto From(PersonaPackage package, int personaCount, bool isEnabled) => new(
        package.Id, package.DisplayName, package.Description, package.Category, package.IsPublished,
        package.IsDefaultIncluded, personaCount, package.UpdatedAtUtc, isEnabled);
}
