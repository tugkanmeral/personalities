using Personalities.Api.Auth;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>Served from DashboardService's in-memory cache; storage is only read on a cold or invalidated cache.</summary>
public static class DashboardEndpoints
{
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/dashboard/demographics", async (
            string? label, bool? refresh, ICurrentUserContext user, DashboardService dashboard) =>
        {
            var result = await dashboard.GetDemographicsAsync(user.ToScope(), label, refresh ?? false);
            return Results.Ok(result);
        }).RequirePermission(Permissions.DashboardRead);

        app.MapGet("/api/dashboard/token-usage", async (
            bool? refresh, ICurrentUserContext user, DashboardService dashboard) =>
        {
            var result = await dashboard.GetTokenUsageAsync(user.ToScope(), refresh ?? false);
            return Results.Ok(result);
        }).RequirePermission(Permissions.DashboardRead);
    }
}
