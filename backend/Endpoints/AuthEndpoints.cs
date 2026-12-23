using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

public static class AuthEndpoints
{
    public const string RefreshCookieName = "personalab_refresh";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/login", async (
            LoginRequest? request, HttpContext http, AuthService service, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Email) || string.IsNullOrEmpty(request.Password))
            {
                return Error(StatusCodes.Status400BadRequest, "Email and password are required.", "invalid_request");
            }

            var session = await service.LoginAsync(request.Email, request.Password, ct);
            return session == null
                ? Error(StatusCodes.Status401Unauthorized, "Invalid email or password.", "invalid_credentials")
                : SignIn(http, session);
        }).AllowAnonymous().RequireRateLimiting(AuthSetup.LoginRateLimit);

        auth.MapPost("/refresh", async (HttpContext http, AuthService service, CancellationToken ct) =>
        {
            var (status, session) = await service.RefreshAsync(http.Request.Cookies[RefreshCookieName], ct);
            switch (status)
            {
                case RefreshStatus.Ok:
                    return SignIn(http, session!);
                case RefreshStatus.Conflict:
                    // The cookie is left alone: the winning request has already replaced it
                    return Error(StatusCodes.Status409Conflict,
                        "The session was just refreshed by another request. Try again.", "refresh_conflict");
                default:
                    DeleteRefreshCookie(http);
                    return Error(StatusCodes.Status401Unauthorized,
                        "The session has expired. Please sign in again.", "invalid_refresh_token");
            }
        }).AllowAnonymous().RequireRateLimiting(AuthSetup.RefreshRateLimit);

        auth.MapPost("/logout", async (HttpContext http, AuthService service, CancellationToken ct) =>
        {
            DeleteRefreshCookie(http);
            await service.LogoutAsync(http.Request.Cookies[RefreshCookieName], ct);
            return Results.NoContent();
        }).AllowAnonymous();

        auth.MapGet("/me", async (ICurrentUserContext currentUser, AuthService service, CancellationToken ct) =>
        {
            var user = await service.GetMeAsync(currentUser.UserId, ct);
            return user != null
                ? Results.Ok(user)
                : Error(StatusCodes.Status401Unauthorized, "Authentication is required.", "unauthenticated");
        });

        auth.MapPost("/change-password", async (
            ChangePasswordRequest? request,
            HttpContext http,
            ICurrentUserContext currentUser,
            AuthService service,
            CancellationToken ct) =>
        {
            var (status, error, session) = await service.ChangePasswordAsync(
                currentUser.UserId, request?.CurrentPassword ?? string.Empty, request?.NewPassword, ct);
            return status switch
            {
                ChangePasswordStatus.Ok => SignIn(http, session!),
                // 400 rather than 401, which would make the client try to refresh its session
                ChangePasswordStatus.InvalidCurrentPassword => Error(StatusCodes.Status400BadRequest,
                    "The current password is incorrect.", "invalid_current_password"),
                ChangePasswordStatus.InvalidNewPassword => Error(StatusCodes.Status400BadRequest,
                    error!, "invalid_password"),
                _ => Error(StatusCodes.Status409Conflict,
                    "The account was changed by another request. Try again.", "conflict")
            };
        }).RequireRateLimiting(AuthSetup.LoginRateLimit);
    }

    private static IResult Error(int statusCode, string message, string code) =>
        Results.Json(new ApiError(message, code), statusCode: statusCode);

    private static IResult SignIn(HttpContext http, AuthSession session)
    {
        var options = RefreshCookieOptions(http);
        options.Expires = session.RefreshExpiresAtUtc;
        http.Response.Cookies.Append(RefreshCookieName, session.RefreshToken, options);
        return Results.Ok(session.Response);
    }

    private static void DeleteRefreshCookie(HttpContext http) =>
        http.Response.Cookies.Delete(RefreshCookieName, RefreshCookieOptions(http));

    private static CookieOptions RefreshCookieOptions(HttpContext http) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth",
        Secure = http.Request.IsHttps
    };
}
