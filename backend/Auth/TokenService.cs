using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Auth;

public static class AppClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string TenantId = "tenant_id";
    public const string Permission = "perm";
    public const string SecurityStamp = "ver";
    public const string TokenId = "jti";
}

public class TokenService
{
    private readonly JwtSettings _settings;
    private readonly TimeProvider _time;
    private readonly SigningCredentials _credentials;
    private readonly JsonWebTokenHandler _handler = new();

    public TokenService(IOptions<JwtSettings> settings, TimeProvider time)
    {
        _settings = settings.Value;
        _time = time;
        _credentials = new SigningCredentials(CreateKey(_settings), SecurityAlgorithms.HmacSha256);
    }

    public static SymmetricSecurityKey CreateKey(JwtSettings settings) =>
        new(Encoding.UTF8.GetBytes(settings.SigningKey));

    public (string Token, DateTime ExpiresAtUtc) CreateAccessToken(AppUser user)
    {
        // JWT times have second precision; truncate so the returned expiry equals the exp claim.
        var now = DateTimeOffset.FromUnixTimeSeconds(_time.GetUtcNow().ToUnixTimeSeconds()).UtcDateTime;
        var expiresAtUtc = now.AddMinutes(_settings.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [AppClaims.Subject] = user.Id,
            [AppClaims.Email] = user.Email,
            [AppClaims.Name] = user.DisplayName,
            [AppClaims.Role] = user.Role,
            [AppClaims.Permission] = Permissions
                .Resolve(user.Role, user.ExtraPermissions, user.RevokedPermissions)
                .ToArray(),
            [AppClaims.SecurityStamp] = user.SecurityStamp,
            [AppClaims.TokenId] = Guid.NewGuid().ToString("N")
        };
        if (user.TenantId != null)
        {
            claims[AppClaims.TenantId] = user.TenantId;
        }

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expiresAtUtc,
            Claims = claims,
            SigningCredentials = _credentials
        });

        return (token, expiresAtUtc);
    }

    public (string Raw, string Hash) CreateRefreshSecret()
    {
        var raw = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (raw, HashRefreshToken(raw));
    }

    public static string HashRefreshToken(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
