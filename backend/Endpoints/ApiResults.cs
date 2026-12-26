using Personalities.Api.Models;

namespace Personalities.Api.Endpoints;

/// <summary>
/// The error answers of the API. An id from the request is never repeated, and "does not exist" and "belongs to
/// somebody else" share one answer.
/// </summary>
public static class ApiResults
{
    public static IResult Error(int statusCode, string message, string code) =>
        Results.Json(new ApiError(message, code), statusCode: statusCode);

    public static IResult Invalid(string message, string code = "validation_error") =>
        Error(StatusCodes.Status400BadRequest, message, code);

    public static IResult PersonaNotFound() =>
        Error(StatusCodes.Status404NotFound, "Persona not found.", "persona_not_found");

    public static IResult TenantNotFound() =>
        Error(StatusCodes.Status404NotFound, "Tenant not found.", "tenant_not_found");

    public static IResult PackageNotFound() =>
        Error(StatusCodes.Status404NotFound, "Package not found.", "package_not_found");

    /// <summary>Persona ids from a request body without blanks and duplicates.</summary>
    public static List<string> DistinctIds(List<string>? ids) =>
        (ids ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
}
