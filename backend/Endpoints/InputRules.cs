using Personalities.Api.Auth;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>
/// Checks for request fields. Each returns null or a message naming the field, which the UI shows as it is.
/// </summary>
public static class InputRules
{
    private const int MaxNameLength = 100;
    private const int MaxDescriptionLength = 1000;
    private const int MaxEmailLength = 254;

    public static string? Name(string field, string? value) =>
        string.IsNullOrWhiteSpace(value) ? $"{field} is required." : TooLong(field, value, MaxNameLength);

    /// <summary>A field that must be sent but may be empty.</summary>
    public static string? Text(string field, string? value) =>
        value == null ? $"{field} is required." : TooLong(field, value, MaxNameLength);

    public static string? Description(string? value) =>
        value == null ? "Description is required." : TooLong("Description", value, MaxDescriptionLength);

    public static string? Limit(string field, int? value) =>
        value is null or < 0 ? $"{field} must be a whole number, 0 or more." : null;

    public static string? Flag(string field, bool? value) => value == null ? $"{field} must be true or false." : null;

    public static string? Key(string field, string? value) => PersonaLabels.IsKey(value)
        ? null
        : $"{field} may only contain lower-case letters, digits and single hyphens, and at most " +
          $"{PersonaLabels.MaxLength} characters.";

    public static string? Email(string? value) => !AuthRepository.IsValidEmail(value)
        ? "Email must be a valid email address."
        : TooLong("Email", value!, MaxEmailLength);

    /// <summary>The 400 answer for the first problem of a new account, or null.</summary>
    public static IResult? NewAccount(string? email, string? displayName, string? password)
    {
        if ((Email(email) ?? Name("Display name", displayName)) is { } error)
        {
            return ApiResults.Invalid(error);
        }

        return NewPassword(password);
    }

    public static IResult? NewPassword(string? password) => PasswordService.ValidateNew(password) is { } error
        ? ApiResults.Invalid(error, "invalid_password")
        : null;

    private static string? TooLong(string field, string value, int maxLength) =>
        value.Trim().Length > maxLength ? $"{field} must be at most {maxLength} characters long." : null;
}
