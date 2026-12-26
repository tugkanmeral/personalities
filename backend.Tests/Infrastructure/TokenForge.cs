using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Personalities.Api.Auth;
using Personalities.Api.Models;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>Builds access tokens from scratch. The defaults give a valid token; each test breaks one thing.</summary>
public sealed class TokenForge
{
    public string SigningKey { get; set; }
    public string Issuer { get; set; } = TestSecrets.Issuer;
    public string Audience { get; set; } = TestSecrets.Audience;
    public string Algorithm { get; set; } = SecurityAlgorithms.HmacSha256;
    public DateTime NotBefore { get; set; } = DateTime.UtcNow.AddMinutes(-10);
    public DateTime Expires { get; set; } = DateTime.UtcNow.AddMinutes(10);
    public bool OmitExpiry { get; set; }
    public Dictionary<string, object> Claims { get; }

    public TokenForge(TestSecrets secrets, AppUser user)
    {
        SigningKey = secrets.SigningKey;
        Claims = new Dictionary<string, object>
        {
            [AppClaims.Subject] = user.Id,
            [AppClaims.Email] = user.Email,
            [AppClaims.Name] = user.DisplayName,
            [AppClaims.Role] = user.Role,
            [AppClaims.Permission] = Permissions.Resolve(user.Role, user.ExtraPermissions, user.RevokedPermissions).ToArray(),
            [AppClaims.SecurityStamp] = user.SecurityStamp,
            [AppClaims.TokenId] = Guid.NewGuid().ToString("N")
        };
        if (user.TenantId != null)
        {
            Claims[AppClaims.TenantId] = user.TenantId;
        }
    }

    public string Sign() => new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(
        new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            NotBefore = NotBefore,
            Expires = OmitExpiry ? null : Expires,
            Claims = Claims,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), Algorithm)
        });

    /// <summary>The same claims with an unsigned header such as {"alg":"none"}.</summary>
    public string Unsigned(string alg)
    {
        var payload = Sign().Split('.')[1];
        return $"{Encode(new { alg, typ = "JWT" })}.{payload}.";
    }

    /// <summary>Changes the payload of a signed token but keeps its signature.</summary>
    public static string Tamper(string token, string claim, object value)
    {
        var parts = token.Split('.');
        var payload = JsonSerializer.Deserialize<Dictionary<string, object>>(Base64UrlEncoder.Decode(parts[1]))!;
        payload[claim] = value;
        return $"{parts[0]}.{Encode(payload)}.{parts[2]}";
    }

    private static string Encode(object value) => Base64UrlEncoder.Encode(JsonSerializer.Serialize(value));
}
