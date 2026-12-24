using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>
/// Persona packages: god maintains and publishes them, the tenant's manager switches the allowed ones on and off.
/// Access always follows from allowed, enabled and published together, read fresh, so changes need no ordering.
/// </summary>
public static class PackageEndpoints
{
    public static void MapPackageEndpoints(this IEndpointRouteBuilder app)
    {
        MapPlatformPackages(app);
        MapTenantPackages(app);
    }

    private static void MapPlatformPackages(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/packages", async (TenantRepository packages, CancellationToken ct) =>
        {
            var list = await packages.ListPackagesAsync(publishedOnly: false, ct);
            var counts = await packages.CountPersonasAsync(list.Select(p => p.Id).ToList(), ct);
            return Results.Ok(list.Select(p => PackageDto.From(p, counts.GetValueOrDefault(p.Id))));
        }).RequirePermission(Permissions.PackagesPublish);

        app.MapPost("/api/packages", async (
            CreatePackageRequest request, ICurrentUserContext user, TenantRepository packages, CancellationToken ct) =>
        {
            var error = InputRules.Key("Key", request.Key) ??
                        CheckDetails(request.DisplayName, request.Description, request.Category, request.IsDefaultIncluded);
            if (error != null)
            {
                return ApiResults.Invalid(error);
            }

            var package = new PersonaPackage
            {
                Id = request.Key!,
                DisplayName = request.DisplayName!.Trim(),
                Description = request.Description!.Trim(),
                Category = request.Category!.Trim(),
                IsDefaultIncluded = request.IsDefaultIncluded!.Value,
                IsPublished = request.IsPublished ?? false,
                CreatedByUserId = user.UserId
            };
            return await packages.TryInsertPackageAsync(package, ct)
                ? await PackageResultAsync(package, packages, ct)
                : ApiResults.Error(StatusCodes.Status409Conflict,
                    "A package with this key already exists.", "package_exists");
        }).RequirePermission(Permissions.PackagesPublish);

        app.MapPut("/api/packages/{key}", async (
            string key, UpdatePackageRequest request, TenantRepository packages, CancellationToken ct) =>
        {
            var error = CheckDetails(
                request.DisplayName, request.Description, request.Category, request.IsDefaultIncluded);
            if (error != null)
            {
                return ApiResults.Invalid(error);
            }

            var package = await packages.UpdatePackageAsync(key, request.DisplayName!.Trim(),
                request.Description!.Trim(), request.Category!.Trim(), request.IsDefaultIncluded!.Value, ct);
            return await PackageResultAsync(package, packages, ct);
        }).RequirePermission(Permissions.PackagesPublish);

        app.MapPut("/api/packages/{key}/publish", async (
            string key,
            PublishPackageRequest request,
            TenantRepository packages,
            DashboardService dashboard,
            CancellationToken ct) =>
        {
            if (InputRules.Flag("Published", request.Published) is { } error)
            {
                return ApiResults.Invalid(error);
            }

            var package = await packages.SetPublishedAsync(key, request.Published!.Value, ct);
            dashboard.InvalidatePersonas(null);
            return await PackageResultAsync(package, packages, ct);
        }).RequirePermission(Permissions.PackagesPublish);
    }

    private static void MapTenantPackages(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/tenant/packages", async (
            ICurrentUserContext user, TenantRepository tenants, CancellationToken ct) =>
        {
            if (await tenants.GetAsync(user.EffectiveTenantId, ct) is not { } tenant)
            {
                return ApiResults.TenantNotFound();
            }

            var list = await tenants.ListPublishedAsync(tenant.AllowedPackageKeys, ct);
            var counts = await tenants.CountPersonasAsync(list.Select(p => p.Id).ToList(), ct);
            return Results.Ok(list.Select(p => TenantPackageDto.From(
                p, counts.GetValueOrDefault(p.Id), tenant.EnabledPackageKeys.Contains(p.Id))));
        }).RequirePermission(Permissions.PackagesToggle);

        app.MapPut("/api/tenant/packages/{key}", async (
            string key,
            TogglePackageRequest request,
            ICurrentUserContext user,
            TenantRepository tenants,
            SessionValidator sessions,
            DashboardService dashboard,
            CancellationToken ct) =>
        {
            if (InputRules.Flag("Enabled", request.Enabled) is { } error)
            {
                return ApiResults.Invalid(error);
            }

            // One answer for unknown, unpublished and not allowed: a manager must not learn which packages exist
            var tenantId = user.EffectiveTenantId;
            var enabled = request.Enabled!.Value;
            if (await tenants.GetPackageAsync(key, ct) is not { IsPublished: true } package ||
                await tenants.SetPackageEnabledAsync(tenantId, key, enabled, ct) == null)
            {
                return ApiResults.PackageNotFound();
            }

            sessions.InvalidateTenant(tenantId);
            dashboard.InvalidatePersonas(tenantId);
            var counts = await tenants.CountPersonasAsync([key], ct);
            return Results.Ok(TenantPackageDto.From(package, counts.GetValueOrDefault(key), enabled));
        }).RequirePermission(Permissions.PackagesToggle);
    }

    private static string? CheckDetails(
        string? displayName, string? description, string? category, bool? isDefaultIncluded) =>
        InputRules.Name("Display name", displayName) ??
        InputRules.Description(description) ??
        InputRules.Text("Category", category) ??
        InputRules.Flag("Default included", isDefaultIncluded);

    private static async Task<IResult> PackageResultAsync(
        PersonaPackage? package, TenantRepository packages, CancellationToken ct)
    {
        if (package == null)
        {
            return ApiResults.PackageNotFound();
        }

        var counts = await packages.CountPersonasAsync([package.Id], ct);
        return Results.Ok(PackageDto.From(package, counts.GetValueOrDefault(package.Id)));
    }
}
