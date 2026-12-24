using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Repositories;

namespace Personalities.Api.Services;

/// <summary>A new access token for the response body plus the refresh token for the cookie.</summary>
public record AuthSession(AuthResponse Response, string RefreshToken, DateTime RefreshExpiresAtUtc);

public enum RefreshStatus
{
    Ok,
    Invalid,

    /// <summary>Another request rotated the token a moment ago; the caller should retry with the new cookie.</summary>
    Conflict
}

public enum ChangePasswordStatus
{
    Ok,
    InvalidCurrentPassword,
    InvalidNewPassword,
    Conflict
}

public class AuthService
{
    private readonly AuthRepository _users;
    private readonly TenantRepository _tenants;
    private readonly PasswordService _passwords;
    private readonly TokenService _tokens;
    private readonly SessionValidator _sessions;
    private readonly JwtSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        AuthRepository users,
        TenantRepository tenants,
        PasswordService passwords,
        TokenService tokens,
        SessionValidator sessions,
        IOptions<JwtSettings> settings,
        TimeProvider time,
        ILogger<AuthService> logger)
    {
        _users = users;
        _tenants = tenants;
        _passwords = passwords;
        _tokens = tokens;
        _sessions = sessions;
        _settings = settings.Value;
        _time = time;
        _logger = logger;
    }

    /// <summary>Returns null for every kind of failure, so callers cannot reveal which one it was.</summary>
    public async Task<AuthSession?> LoginAsync(string email, string password, CancellationToken ct)
    {
        var user = await _users.FindByEmailAsync(email, ct);
        if (user == null)
        {
            _passwords.VerifyDummy(password);
            return null;
        }

        var verification = _passwords.Verify(user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return null;
        }

        var (allowed, tenant) = await CheckAccessAsync(user, ct);
        if (!allowed)
        {
            return null;
        }

        var needsRehash = verification == PasswordVerificationResult.SuccessRehashNeeded;
        await _users.RecordLoginAsync(
            user.Id,
            needsRehash ? user.PasswordHash : null,
            needsRehash ? _passwords.Hash(password) : null,
            ct);

        return await StartSessionAsync(user, tenant, ct);
    }

    /// <summary>
    /// Rotates a refresh token. The child is inserted before the parent is claimed, so a concurrent logout or
    /// family revocation always sees it; only the request that wins the claim keeps its child.
    /// </summary>
    public async Task<(RefreshStatus Status, AuthSession? Session)> RefreshAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(rawToken))
        {
            return (RefreshStatus.Invalid, null);
        }

        var parent = await _users.FindRefreshTokenAsync(TokenService.HashRefreshToken(rawToken), ct);
        if (parent == null)
        {
            return (RefreshStatus.Invalid, null);
        }

        if (parent.RevokedAtUtc != null)
        {
            return (await HandleRevokedTokenAsync(parent, ct), null);
        }

        if (parent.ExpiresAtUtc <= UtcNow)
        {
            return (RefreshStatus.Invalid, null);
        }

        var user = await _users.GetUserAsync(parent.UserId, ct);
        if (user == null || user.SecurityStamp != parent.SecurityStamp)
        {
            return (RefreshStatus.Invalid, null);
        }

        var (allowed, tenant) = await CheckAccessAsync(user, ct);
        if (!allowed)
        {
            return (RefreshStatus.Invalid, null);
        }

        var (child, rawChild) = CreateRefreshToken(user, parent.TokenFamilyId, parent.SecurityStamp);
        await _users.InsertRefreshTokenAsync(child, ct);

        if (!await _users.TryClaimRefreshTokenAsync(parent.Id, child.Id, UtcNow, ct))
        {
            await _users.DeleteRefreshTokenAsync(child.Id, CancellationToken.None);
            var current = await _users.FindRefreshTokenAsync(parent.TokenHash, ct);
            return current?.RevokedAtUtc != null
                ? (await HandleRevokedTokenAsync(current, ct), null)
                : (RefreshStatus.Invalid, null);
        }

        return (RefreshStatus.Ok, CreateSession(user, tenant, child, rawChild));
    }

    /// <summary>Ends this login only; the user's other devices stay signed in.</summary>
    public async Task LogoutAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(rawToken))
        {
            return;
        }

        var token = await _users.FindRefreshTokenAsync(TokenService.HashRefreshToken(rawToken), ct);
        if (token != null)
        {
            await _users.RevokeFamilyAsync(token.TokenFamilyId, ct);
        }
    }

    public async Task<(ChangePasswordStatus Status, string? Error, AuthSession? Session)> ChangePasswordAsync(
        string userId, string currentPassword, string? newPassword, CancellationToken ct)
    {
        var user = await _users.GetUserAsync(userId, ct);
        if (user == null)
        {
            return (ChangePasswordStatus.Conflict, null, null);
        }

        if (_passwords.Verify(user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
        {
            return (ChangePasswordStatus.InvalidCurrentPassword, null, null);
        }

        var error = PasswordService.ValidateNew(newPassword);
        if (error == null && newPassword == currentPassword)
        {
            error = "The new password must be different from the current password.";
        }

        if (error != null)
        {
            return (ChangePasswordStatus.InvalidNewPassword, error, null);
        }

        var updated = await _users.TryChangePasswordAsync(
            userId, user.SecurityStamp, _passwords.Hash(newPassword!), ct);
        if (updated == null)
        {
            return (ChangePasswordStatus.Conflict, null, null);
        }

        // The password is already changed: finish the cleanup even if the client disconnects
        _sessions.InvalidateUser(userId);
        await _users.RevokeAllForUserAsync(userId, CancellationToken.None);

        var tenant = updated.TenantId == null ? null : await _tenants.GetAsync(updated.TenantId, ct);
        return (ChangePasswordStatus.Ok, null, await StartSessionAsync(updated, tenant, ct));
    }

    public async Task<AuthUserDto?> GetMeAsync(string userId, CancellationToken ct)
    {
        var user = await _users.GetUserAsync(userId, ct);
        if (user == null)
        {
            return null;
        }

        var tenant = user.TenantId == null ? null : await _tenants.GetAsync(user.TenantId, ct);
        return ToDto(user, tenant);
    }

    /// <summary>
    /// A token rotated within the grace window means two tabs refreshed at once. Any other use of a revoked
    /// token is treated as theft and revokes the whole family.
    /// </summary>
    private async Task<RefreshStatus> HandleRevokedTokenAsync(RefreshToken token, CancellationToken ct)
    {
        if (token.ReplacedByTokenId != null &&
            _settings.RefreshReuseGraceSeconds > 0 &&
            UtcNow - token.RevokedAtUtc <= TimeSpan.FromSeconds(_settings.RefreshReuseGraceSeconds))
        {
            return RefreshStatus.Conflict;
        }

        if (token.ReplacedByTokenId != null)
        {
            _logger.LogWarning("Rotated refresh token reused for user {UserId}; revoking its token family.", token.UserId);
        }
        else
        {
            // Ended by a sign-out, password reset or access change, not rotated: an open tab simply tries again
            _logger.LogInformation("Refresh refused for user {UserId}: the session was ended.", token.UserId);
        }

        await _users.RevokeFamilyAsync(token.TokenFamilyId, ct);
        return RefreshStatus.Invalid;
    }

    private async Task<(bool Allowed, Tenant? Tenant)> CheckAccessAsync(AppUser user, CancellationToken ct)
    {
        if (!user.IsActive)
        {
            return (false, null);
        }

        if (user.Role == Roles.God)
        {
            return (true, null);
        }

        var tenant = user.TenantId == null ? null : await _tenants.GetAsync(user.TenantId, ct);
        return (tenant is { Status: TenantStatus.Active }, tenant);
    }

    private async Task<AuthSession> StartSessionAsync(AppUser user, Tenant? tenant, CancellationToken ct)
    {
        var (token, raw) = CreateRefreshToken(user, Guid.NewGuid().ToString("N"), user.SecurityStamp);
        await _users.InsertRefreshTokenAsync(token, ct);
        return CreateSession(user, tenant, token, raw);
    }

    private (RefreshToken Token, string Raw) CreateRefreshToken(AppUser user, string familyId, string securityStamp)
    {
        var (raw, hash) = _tokens.CreateRefreshSecret();
        var now = UtcNow;
        return (new RefreshToken
        {
            UserId = user.Id,
            TenantId = user.TenantId,
            TokenHash = hash,
            TokenFamilyId = familyId,
            SecurityStamp = securityStamp,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddDays(_settings.RefreshTokenDays)
        }, raw);
    }

    private AuthSession CreateSession(AppUser user, Tenant? tenant, RefreshToken refreshToken, string rawRefreshToken)
    {
        var (accessToken, expiresAtUtc) = _tokens.CreateAccessToken(user);
        return new AuthSession(
            new AuthResponse(accessToken, expiresAtUtc, ToDto(user, tenant)),
            rawRefreshToken,
            refreshToken.ExpiresAtUtc);
    }

    private static AuthUserDto ToDto(AppUser user, Tenant? tenant) => new(
        user.Id,
        user.Email,
        user.DisplayName,
        user.Role,
        user.TenantId,
        tenant?.Name,
        Permissions.Resolve(user.Role, user.ExtraPermissions, user.RevokedPermissions));

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;
}
