using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Personalities.Api.Models;

namespace Personalities.Api.Auth;

public class PasswordService
{
    public const int MinLength = 10;
    public const int MaxLength = 128;

    private static readonly AppUser HasherUser = new(); // PasswordHasher ignores the user instance

    private readonly PasswordHasher<AppUser> _hasher = new(Options.Create(new PasswordHasherOptions
    {
        IterationCount = 210_000
    }));

    // Computed up front so the first login for an unknown email takes as long as any other.
    private readonly string _dummyHash;

    public PasswordService()
    {
        _dummyHash = Hash(Guid.NewGuid().ToString("N"));
    }

    public string Hash(string password) => _hasher.HashPassword(HasherUser, password);

    public PasswordVerificationResult Verify(string hash, string password) =>
        _hasher.VerifyHashedPassword(HasherUser, hash, password);

    /// <summary>Spends the cost of a real verification so response time does not reveal unknown emails.</summary>
    public void VerifyDummy(string password) => Verify(_dummyHash, password);

    /// <summary>Returns an error message, or null when the password is acceptable.</summary>
    public static string? ValidateNew(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinLength)
        {
            return $"Password must be at least {MinLength} characters long.";
        }

        return password.Length > MaxLength
            ? $"Password must be at most {MaxLength} characters long."
            : null;
    }
}
