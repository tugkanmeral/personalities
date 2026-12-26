using Microsoft.Extensions.Caching.Memory;
using Personalities.Api.Models;
using Personalities.Api.Repositories;

namespace Personalities.Api.Auth;

/// <summary>
/// Checks on every request that the token's user is still active, unchanged and in an active tenant.
/// Lookups are cached briefly; write to the database first, then call Invalidate*.
/// </summary>
public class SessionValidator
{
    /// <summary>Upper bound for changes made by another instance to take effect.</summary>
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(15);

    private readonly AuthRepository _users;
    private readonly TenantRepository _tenants;
    private readonly IMemoryCache _cache;

    // Bumped on every invalidation so a load that raced with a write never leaves stale data in the cache.
    private int _version;

    public SessionValidator(AuthRepository users, TenantRepository tenants, IMemoryCache cache)
    {
        _users = users;
        _tenants = tenants;
        _cache = cache;
    }

    public async Task<bool> IsValidAsync(string userId, string stamp, string? tenantId, CancellationToken ct)
    {
        var user = await GetOrLoadAsync(UserKey(userId), async () =>
        {
            var loaded = await _users.GetUserAsync(userId, ct);
            return loaded == null
                ? null
                : new UserState(loaded.IsActive, loaded.SecurityStamp, loaded.Role, loaded.TenantId);
        });

        if (user is not { IsActive: true } || user.SecurityStamp != stamp || user.TenantId != tenantId)
        {
            return false;
        }

        if (user.Role == Roles.God)
        {
            return tenantId == null;
        }

        return tenantId != null &&
               await GetTenantAsync(tenantId, ct) is { Status: TenantStatus.Active };
    }

    public Task<Tenant?> GetTenantAsync(string tenantId, CancellationToken ct) =>
        GetOrLoadAsync(TenantKey(tenantId), () => _tenants.GetAsync(tenantId, ct));

    public void InvalidateUser(string userId) => Invalidate(UserKey(userId));

    public void InvalidateTenant(string tenantId) => Invalidate(TenantKey(tenantId));

    private void Invalidate(string key)
    {
        Interlocked.Increment(ref _version);
        _cache.Remove(key);
    }

    private async Task<T?> GetOrLoadAsync<T>(string key, Func<Task<T?>> load) where T : class
    {
        if (_cache.TryGetValue(key, out T? cached))
        {
            return cached;
        }

        var version = Volatile.Read(ref _version);
        var value = await load();
        if (value != null)
        {
            _cache.Set(key, value, CacheLifetime);

            // Checked after Set: an invalidation either shows up here or runs its own Remove after our Set.
            if (Volatile.Read(ref _version) != version)
            {
                _cache.Remove(key);
            }
        }

        return value;
    }

    private static string UserKey(string userId) => $"session:user:{userId}";
    private static string TenantKey(string tenantId) => $"session:tenant:{tenantId}";

    private sealed record UserState(bool IsActive, string SecurityStamp, string Role, string? TenantId);
}
