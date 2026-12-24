using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>Tenant administration. These routes act on the id in the path, not on the effective tenant.</summary>
public static class TenantEndpoints
{
    public static void MapTenantEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/tenants", async (TenantRepository tenants, AuthRepository users, CancellationToken ct) =>
        {
            var list = await tenants.ListAsync(ct);
            var userCounts = await users.CountActiveUsersAsync(list.Select(t => t.Id).ToList(), ct);
            return Results.Ok(list.Select(t => TenantDto.From(t, userCounts.GetValueOrDefault(t.Id))));
        }).RequirePermission(Permissions.TenantsManage);

        app.MapPost("/api/tenants", async (
            CreateTenantRequest request,
            TenantRepository tenants,
            AuthRepository users,
            PasswordService passwords,
            CancellationToken ct) =>
        {
            var error = InputRules.Name("Name", request.Name) ??
                        InputRules.Key("Slug", request.Slug) ??
                        InputRules.Text("Plan", request.Plan) ??
                        InputRules.Limit("Max users", request.MaxUsers) ??
                        InputRules.Limit("Max custom personas", request.MaxCustomPersonas) ??
                        (request.Manager == null ? "Manager is required." : null);
            if (error != null)
            {
                return ApiResults.Invalid(error);
            }

            var manager = request.Manager!;
            if (InputRules.NewAccount(manager.Email, manager.DisplayName, manager.Password) is { } accountError)
            {
                return accountError;
            }

            var allowed = request.AllowedPackageKeys == null
                ? (await tenants.ListPackagesAsync(publishedOnly: false, ct))
                    .Where(p => p.IsDefaultIncluded).Select(p => p.Id).ToList()
                : await FindPackageKeysAsync(tenants, request.AllowedPackageKeys, ct);
            if (allowed == null)
            {
                return UnknownPackage();
            }

            // Nothing is enabled: only the tenant's manager opens packages to the users
            var tenant = new Tenant
            {
                Name = request.Name!.Trim(),
                Slug = request.Slug!,
                Plan = request.Plan!.Trim(),
                MaxUsers = request.MaxUsers!.Value,
                MaxCustomPersonas = request.MaxCustomPersonas!.Value,
                AllowedPackageKeys = allowed
            };
            var user = NewManager(tenant.Id, manager, passwords);
            if (!await tenants.TryInsertAsync(tenant, ct))
            {
                return ApiResults.Error(StatusCodes.Status409Conflict, "This slug is already in use.", "slug_in_use");
            }

            // From here on a disconnected client must not leave a tenant without a manager
            var result = await users.CreateTenantUserAsync(user, CancellationToken.None);
            if (result != CreateUserResult.Ok)
            {
                await tenants.DeleteAsync(tenant.Id, CancellationToken.None);
                return UserEndpoints.CreateError(result);
            }

            return Results.Ok(TenantDto.From(tenant, userCount: 1));
        }).RequirePermission(Permissions.TenantsManage);

        app.MapPut("/api/tenants/{id}", async (
            string id,
            UpdateTenantRequest request,
            TenantRepository tenants,
            AuthRepository users,
            SessionValidator sessions,
            CancellationToken ct) =>
        {
            var error = InputRules.Name("Name", request.Name) ??
                        (request.Status is TenantStatus.Active or TenantStatus.Suspended
                            ? null
                            : $"Status must be {TenantStatus.Active} or {TenantStatus.Suspended}.") ??
                        InputRules.Text("Plan", request.Plan) ??
                        InputRules.Limit("Max users", request.MaxUsers) ??
                        InputRules.Limit("Max custom personas", request.MaxCustomPersonas);
            if (error != null)
            {
                return ApiResults.Invalid(error);
            }

            if (id == SystemTenant.Id && request.Status == TenantStatus.Suspended)
            {
                return ApiResults.Error(StatusCodes.Status409Conflict,
                    "The system tenant cannot be suspended.", "system_tenant");
            }

            // A limit below the current usage is fine: it only blocks new entries
            var tenant = await tenants.UpdateAsync(id, request.Name!.Trim(), request.Status!, request.Plan!.Trim(),
                request.MaxUsers!.Value, request.MaxCustomPersonas!.Value, ct);
            sessions.InvalidateTenant(id);
            return await TenantResultAsync(tenant, users, ct);
        }).RequirePermission(Permissions.TenantsManage);

        app.MapPut("/api/tenants/{id}/allowed-packages", async (
            string id,
            AllowedPackagesRequest request,
            TenantRepository tenants,
            AuthRepository users,
            SessionValidator sessions,
            DashboardService dashboard,
            CancellationToken ct) =>
        {
            if (request.PackageKeys == null)
            {
                return ApiResults.Invalid("Package keys are required.");
            }

            if (await FindPackageKeysAsync(tenants, request.PackageKeys, ct) is not { } keys)
            {
                return UnknownPackage();
            }

            var tenant = await tenants.SetAllowedPackagesAsync(id, keys, ct);
            sessions.InvalidateTenant(id);
            dashboard.InvalidatePersonas(id);
            return await TenantResultAsync(tenant, users, ct);
        }).RequirePermission(Permissions.TenantsManage);

        app.MapPost("/api/tenants/{id}/managers", async (
            string id, ManagerInput request, AuthRepository users, PasswordService passwords, CancellationToken ct) =>
        {
            if (InputRules.NewAccount(request.Email, request.DisplayName, request.Password) is { } error)
            {
                return error;
            }

            var user = NewManager(id, request, passwords);
            var result = await users.CreateTenantUserAsync(user, ct);
            return result == CreateUserResult.Ok
                ? Results.Ok(TenantUserDto.From(user))
                : UserEndpoints.CreateError(result);
        }).RequirePermission(Permissions.TenantsManage);
    }

    private static AppUser NewManager(string tenantId, ManagerInput input, PasswordService passwords) => new()
    {
        TenantId = tenantId,
        Email = input.Email!.Trim(),
        DisplayName = input.DisplayName!.Trim(),
        PasswordHash = passwords.Hash(input.Password!),
        Role = Roles.Manager
    };

    /// <summary>The distinct keys, or null if one of them is not a package.</summary>
    private static async Task<List<string>?> FindPackageKeysAsync(
        TenantRepository tenants, List<string?> requested, CancellationToken ct)
    {
        var keys = requested.Select(key => key ?? string.Empty).Distinct().ToList();
        return await tenants.CountExistingAsync(keys, ct) == keys.Count ? keys : null;
    }

    private static IResult UnknownPackage() =>
        ApiResults.Invalid("One of the packages does not exist.", "unknown_package");

    private static async Task<IResult> TenantResultAsync(Tenant? tenant, AuthRepository users, CancellationToken ct)
    {
        if (tenant == null)
        {
            return ApiResults.TenantNotFound();
        }

        var userCounts = await users.CountActiveUsersAsync([tenant.Id], ct);
        return Results.Ok(TenantDto.From(tenant, userCounts.GetValueOrDefault(tenant.Id)));
    }
}
