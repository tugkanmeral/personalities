using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Personalities.Api.Models;

[BsonIgnoreExtraElements]
public class AppUser
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Null only for god users.</summary>
    public string? TenantId { get; set; }

    public string Email { get; set; } = string.Empty;

    /// <summary>Lookup key; always produced by AuthRepository.NormalizeEmail.</summary>
    public string EmailNormalized { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    [JsonIgnore]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>One of the constants in Auth.Roles.</summary>
    public string Role { get; set; } = string.Empty;

    public List<string> ExtraPermissions { get; set; } = new();
    public List<string> RevokedPermissions { get; set; } = new();
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Embedded in access and refresh tokens. Rotating it (password, role, permission or activation change)
    /// invalidates everything issued before.
    /// </summary>
    [JsonIgnore]
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public DateTime? LastLoginAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[BsonIgnoreExtraElements]
public class RefreshToken
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string UserId { get; set; } = string.Empty;
    public string? TenantId { get; set; }

    /// <summary>SHA-256 of the cookie value; the raw token is never stored.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Shared by every token rotated from the same login.</summary>
    public string TokenFamilyId { get; set; } = string.Empty;

    /// <summary>The user's stamp at login, copied on rotation. A token with an outdated stamp is useless.</summary>
    public string SecurityStamp { get; set; } = string.Empty;

    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }

    /// <summary>Set only when the token was rotated, not when it was revoked by logout or a password change.</summary>
    public string? ReplacedByTokenId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public record LoginRequest(string? Email, string? Password);

public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public record AuthUserDto(
    string Id,
    string Email,
    string DisplayName,
    string Role,
    string? TenantId,
    string? TenantName,
    IReadOnlyList<string> Permissions);

public record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, AuthUserDto User);

public record ApiError(
    string Error,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null);
