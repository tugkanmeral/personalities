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
    UserLimitReached
}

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
    /// Updates a user of the tenant. A role or activation change rotates the security stamp and revokes the
    /// user's refresh tokens; the caller must still invalidate the session cache.
    /// </summary>
    public async Task<UpdateUserResult> UpdateTenantUserAsync(
        string tenantId,
        string userId,
        string actorId,
        string displayName,
        string role,
        bool isActive,
        CancellationToken ct)
    {
        RequireTenantRole(role);

        await using var userLock = await _tenants.AcquireUserLockAsync(tenantId, ct);
        if (userLock == null)
        {
            return UpdateUserResult.NotFound;
        }

        // Uses built-in _id_ unique index
        var users = await UsersAsync(ct);
        var user = await users.Find(x => x.Id == userId && x.TenantId == tenantId).FirstOrDefaultAsync(ct);
        if (user == null)
        {
            return UpdateUserResult.NotFound;
        }

        var accessChanged = user.Role != role || user.IsActive != isActive;
        if (accessChanged && userId == actorId)
        {
            return UpdateUserResult.SelfChange;
        }

        var wasActiveManager = user.IsActive && user.Role == Roles.Manager;
        var staysActiveManager = isActive && role == Roles.Manager;
        if (wasActiveManager && !staysActiveManager)
        {
            // Uses ix_users_tenantId_role
            var activeManagers = await users.CountDocumentsAsync(
                x => x.TenantId == tenantId && x.Role == Roles.Manager && x.IsActive,
                new CountOptions { Limit = 2 },
                ct);
            if (activeManagers < 2)
            {
                return UpdateUserResult.LastManager;
            }
        }

        if (!user.IsActive && isActive && await IsUserLimitReachedAsync(tenantId, ct))
        {
            return UpdateUserResult.UserLimitReached;
        }

        var update = Builders<AppUser>.Update
            .Set(x => x.DisplayName, displayName)
            .Set(x => x.UpdatedAtUtc, UtcNow);
        if (accessChanged)
        {
            update = update
                .Set(x => x.Role, role)
                .Set(x => x.IsActive, isActive)
                .Set(x => x.SecurityStamp, NewStamp());
        }

        await users.UpdateOneAsync(x => x.Id == userId, update, cancellationToken: ct);
        if (accessChanged)
        {
            await RevokeAllForUserAsync(userId, CancellationToken.None);
        }

        return UpdateUserResult.Ok;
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
