using System.Security.Cryptography;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>Credentials generated for one test run; nothing secret is stored in the repository.</summary>
public sealed class TestSecrets
{
    public const string Issuer = "PersonaLab.Tests";
    public const string Audience = "PersonaLab.Tests.Client";

    /// <summary>64 bytes, so the same key is also long enough for HS512 forgeries.</summary>
    public string SigningKey { get; } = Random(48);

    public string GodEmail { get; } = NewEmail("god");
    public string GodPassword { get; } = NewPassword();

    public static string NewPassword() => Random(18);
    public static string NewEmail(string name) => $"{name}-{Guid.NewGuid():N}@example.test";

    private static string Random(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
}
