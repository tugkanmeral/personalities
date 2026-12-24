using System.Net.Mail;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Repositories;

public enum CreateUserResult
{
    Ok,
    EmailInUse,
    UserLimitReached,
    TenantNotFound
}

public enum UpdateUserResult
{
    Ok,
    NotFound,
    LastManager,
    SelfChange,
    InsufficientRights,
    UserLimitReached
}

/// <summary>The new values of a user; null permission lists stay as they are.</summary>
public sealed record TenantUserChange(
    string DisplayName,
    string Role,
    bool IsActive,
    IReadOnlyList<string>? ExtraPermissions = null,
    IReadOnlyList<string>? RevokedPermissions = null);

/// <summary>
/// Users and refresh tokens. This class never touches the session cache: after a successful user change the
/// caller must call SessionValidator.InvalidateUser.
/// </summary>
public class AuthRepository
{
    private readonly MongoContext _mongo;
    private readonly TenantRepository _tenants;
    private readonly MongoDbSettings _settings;
    private readonly TimeProvider _time;

    public AuthRepository(
        MongoContext mongo,
        TenantRepository tenants,
        IOptions<MongoDbSettings> settings,
        TimeProvider time)
    {
        _mongo = mongo;
        _tenants = tenants;
        _settings = settings.Value;
        _time = time;
    }

    /// <summary>Culture-invariant, so lookups behave the same on a Turkish locale.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static bool IsValidEmail(string? email) =>
        MailAddress.TryCreate(email?.Trim(), out var parsed) && parsed.Address == email!.Trim();

    // ================= USERS =================

    public async Task<AppUser?> FindByEmailAsync(string email, CancellationToken ct)
    {
        // Uses ix_users_emailNormalized
        var normalized = NormalizeEmail(email);
        var users = await UsersAsync(ct);
        return await users.Find(x => x.EmailNormalized == normalized).FirstOrDefaultAsync(ct);
    }

    public async Task<AppUser?> GetUserAsync(string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var users = await UsersAsync(ct);
        return await users.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
    }

    /// <summary>All users of the tenant, newest first. God accounts belong to no tenant, so they never appear.</summary>
    public async Task<List<AppUser>> ListTenantUsersAsync(string tenantId, CancellationToken ct)
    {
        // Uses ix_users_tenantId_createdAtUtc_desc
        var users = await UsersAsync(ct);
        return await users.Find(x => x.TenantId == tenantId).SortByDescending(x => x.CreatedAtUtc).ToListAsync(ct);
    }

    public async Task<AppUser?> GetTenantUserAsync(string tenantId, string userId, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var users = await UsersAsync(ct);
        return await users.Find(x => x.Id == userId && x.TenantId == tenantId).FirstOrDefaultAsync(ct);
    }

    /// <summary>Active users per tenant; tenants without any are missing.</summary>
    public async Task<Dictionary<string, int>> CountActiveUsersAsync(
        IReadOnlyCollection<string> tenantIds, CancellationToken ct)
    {
        // Uses the TenantId prefix of an ix_users_tenantId_* index
        var users = await UsersAsync(ct);
        var counts = await users.Aggregate()
            .Match(x => tenantIds.Contains(x.TenantId!) && x.IsActive)
            .Group(x => x.TenantId!, g => new { TenantId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return counts.ToDictionary(x => x.TenantId, x => x.Count);
    }

    /// <summary>Stores the login time and, when given, a rehashed password unless it changed meanwhile.</summary>
    public async Task RecordLoginAsync(string userId, string? oldHash, string? newHash, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var users = await UsersAsync(ct);
        await users.UpdateOneAsync(
            x => x.Id == userId,
            Builders<AppUser>.Update.Set(x => x.LastLoginAtUtc, UtcNow),
            cancellationToken: ct);

        if (oldHash != null && newHash != null)
        {
            await users.UpdateOneAsync(
                x => x.Id == userId && x.PasswordHash == oldHash,
                Builders<AppUser>.Update.Set(x => x.PasswordHash, newHash),
                cancellationToken: ct);
        }
    }

    /// <summary>
    /// Sets the password and rotates the security stamp. Returns the updated user, or null if the user changed
    /// since expectedStamp was read.
    /// </summary>
    public async Task<AppUser?> TryChangePasswordAsync(
        string userId, string expectedStamp, string newHash, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var users = await UsersAsync(ct);
        return await users.FindOneAndUpdateAsync<AppUser>(
            x => x.Id == userId && x.SecurityStamp == expectedStamp,
            Builders<AppUser>.Update
                .Set(x => x.PasswordHash, newHash)
                .Set(x => x.SecurityStamp, NewStamp())
                .Set(x => x.UpdatedAtUtc, UtcNow),
            new FindOneAndUpdateOptions<AppUser> { ReturnDocument = ReturnDocument.After },
            ct);
    }

    public async Task<CreateUserResult> CreateTenantUserAsync(AppUser user, CancellationToken ct)
    {
        RequireTenantRole(user.Role);
        if (string.IsNullOrEmpty(user.TenantId))
        {
            throw new ArgumentException("A tenant user needs a tenant.", nameof(user));
        }

        user.EmailNormalized = NormalizeEmail(user.Email);

        await using var userLock = await _tenants.AcquireUserLockAsync(user.TenantId, ct);
        if (userLock == null)
        {
            return CreateUserResult.TenantNotFound;
        }

        if (user.IsActive && await IsUserLimitReachedAsync(user.TenantId, ct))
        {
            return CreateUserResult.UserLimitReached;
        }

        var users = await UsersAsync(ct);
        try
        {
            await users.InsertOneAsync(user, cancellationToken: ct);
            return CreateUserResult.Ok;
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            return CreateUserResult.EmailInUse;
        }
    }

    /// <summary>
    /// Updates a user of the tenant and returns the stored result. A role, permission or activation change rotates
    /// the security stamp and revokes the user's refresh tokens; the caller must still invalidate the session cache.
    /// </summary>
    public Task<(UpdateUserResult Result, AppUser? User)> UpdateTenantUserAsync(
        string tenantId, string userId, UserActor actor, TenantUserChange change, CancellationToken ct)
    {
        RequireTenantRole(change.Role);
        return ChangeTenantUserAsync(tenantId, userId, actor, _ => change, ct);
    }

    /// <summary>Like UpdateTenantUserAsync with IsActive = false; does nothing if the user is inactive already.</summary>
    public async Task<UpdateUserResult> DeactivateTenantUserAsync(
        string tenantId, string userId, UserActor actor, CancellationToken ct) =>
        (await ChangeTenantUserAsync(tenantId, userId, actor,
            user => new TenantUserChange(user.DisplayName, user.Role, IsActive: false), ct)).Result;

    private async Task<(UpdateUserResult Result, AppUser? User)> ChangeTenantUserAsync(
        string tenantId,
        string userId,
        UserActor actor,
        Func<AppUser, TenantUserChange> getChange,
        CancellationToken ct)
    {
        await using var userLock = await _tenants.AcquireUserLockAsync(tenantId, ct);
        if (userLock == null || await GetTenantUserAsync(tenantId, userId, ct) is not { } user)
        {
            return (UpdateUserResult.NotFound, null);
        }

        var change = getChange(user);
        var extra = change.ExtraPermissions ?? user.ExtraPermissions;
        var revoked = change.RevokedPermissions ?? user.RevokedPermissions;
        var accessChanged = user.Role != change.Role || user.IsActive != change.IsActive ||
                            !extra.ToHashSet().SetEquals(user.ExtraPermissions) ||
                            !revoked.ToHashSet().SetEquals(user.RevokedPermissions);
        if (accessChanged && userId == actor.UserId)
        {
            return (UpdateUserResult.SelfChange, null);
        }

        if (!actor.Covers(user) || !actor.Covers(change.Role, extra, revoked))
        {
            return (UpdateUserResult.InsufficientRights, null);
        }

        if (!accessChanged && user.DisplayName == change.DisplayName)
        {
            return (UpdateUserResult.Ok, user);
        }

        // Uses ix_users_tenantId_role
        var users = await UsersAsync(ct);
        var wasActiveManager = user.IsActive && user.Role == Roles.Manager;
        var staysActiveManager = change.IsActive && change.Role == Roles.Manager;
        if (wasActiveManager && !staysActiveManager)
        {
            var activeManagers = await users.CountDocumentsAsync(
                x => x.TenantId == tenantId && x.Role == Roles.Manager && x.IsActive,
                new CountOptions { Limit = 2 },
                ct);
            if (activeManagers < 2)
            {
                return (UpdateUserResult.LastManager, null);
            }
        }

        if (!user.IsActive && change.IsActive && await IsUserLimitReachedAsync(tenantId, ct))
        {
            return (UpdateUserResult.UserLimitReached, null);
        }

        var update = Builders<AppUser>.Update
            .Set(x => x.DisplayName, change.DisplayName)
            .Set(x => x.UpdatedAtUtc, UtcNow);
        if (accessChanged)
        {
            update = update
                .Set(x => x.Role, change.Role)
                .Set(x => x.IsActive, change.IsActive)
                .Set(x => x.ExtraPermissions, extra.ToList())
                .Set(x => x.RevokedPermissions, revoked.ToList())
                .Set(x => x.SecurityStamp, NewStamp());
        }

        // Uses built-in _id_ unique index
        var updated = await users.FindOneAndUpdateAsync<AppUser>(
            x => x.Id == userId,
            update,
            new FindOneAndUpdateOptions<AppUser> { ReturnDocument = ReturnDocument.After },
            ct);
        if (accessChanged)
        {
            await RevokeAllForUserAsync(userId, CancellationToken.None);
        }

        return (UpdateUserResult.Ok, updated);
    }

    private async Task<bool> IsUserLimitReachedAsync(string tenantId, CancellationToken ct)
    {
        var tenant = await _tenants.GetAsync(tenantId, ct);
        if (tenant is not { MaxUsers: > 0 })
        {
            return false;
        }

        // Uses the TenantId prefix of an ix_users_tenantId_* index
        var users = await UsersAsync(ct);
        var activeUsers = await users.CountDocumentsAsync(
            x => x.TenantId == tenantId && x.IsActive, cancellationToken: ct);
        return activeUsers >= tenant.MaxUsers;
    }

    // ================= REFRESH TOKENS =================

    public async Task InsertRefreshTokenAsync(RefreshToken token, CancellationToken ct)
    {
        var tokens = await RefreshTokensAsync(ct);
        await tokens.InsertOneAsync(token, cancellationToken: ct);
    }

    public async Task<RefreshToken?> FindRefreshTokenAsync(string hash, CancellationToken ct)
    {
        // Uses ix_refreshTokens_tokenHash
        var tokens = await RefreshTokensAsync(ct);
        return await tokens.Find(x => x.TokenHash == hash).FirstOrDefaultAsync(ct);
    }

    /// <summary>Atomically marks a live token as rotated. Exactly one concurrent caller gets true.</summary>
    public async Task<bool> TryClaimRefreshTokenAsync(
        string id, string replacedById, DateTime now, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var tokens = await RefreshTokensAsync(ct);
        var result = await tokens.UpdateOneAsync(
            x => x.Id == id && x.RevokedAtUtc == null && x.ExpiresAtUtc > now,
            Builders<RefreshToken>.Update
                .Set(x => x.RevokedAtUtc, now)
                .Set(x => x.ReplacedByTokenId, replacedById),
            cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    public async Task DeleteRefreshTokenAsync(string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var tokens = await RefreshTokensAsync(ct);
        await tokens.DeleteOneAsync(x => x.Id == id, ct);
    }

    public async Task RevokeFamilyAsync(string familyId, CancellationToken ct)
    {
        // Uses ix_refreshTokens_tokenFamilyId
        var tokens = await RefreshTokensAsync(ct);
        await tokens.UpdateManyAsync(
            x => x.TokenFamilyId == familyId && x.RevokedAtUtc == null,
            Builders<RefreshToken>.Update.Set(x => x.RevokedAtUtc, UtcNow),
            cancellationToken: ct);
    }

    public async Task RevokeAllForUserAsync(string userId, CancellationToken ct)
    {
        // Uses the UserId prefix of ix_refreshTokens_userId_expiresAtUtc_desc
        var tokens = await RefreshTokensAsync(ct);
        await tokens.UpdateManyAsync(
            x => x.UserId == userId && x.RevokedAtUtc == null,
            Builders<RefreshToken>.Update.Set(x => x.RevokedAtUtc, UtcNow),
            cancellationToken: ct);
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    private static string NewStamp() => Guid.NewGuid().ToString("N");

    /// <summary>God users are only created by AuthDataInitializer, never through tenant user management.</summary>
    private static void RequireTenantRole(string role)
    {
        if (role is not (Roles.Manager or Roles.User))
        {
            throw new ArgumentException("Role must be manager or user.", nameof(role));
        }
    }

    private async Task<IMongoCollection<AppUser>> UsersAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<AppUser>(_settings.UsersCollectionName);

    private async Task<IMongoCollection<RefreshToken>> RefreshTokensAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<RefreshToken>(_settings.RefreshTokensCollectionName);
}
