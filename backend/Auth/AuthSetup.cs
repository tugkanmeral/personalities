using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Auth;

/// <summary>
/// Registers authentication, authorization and rate limiting. Settings are always read through IOptions, never
/// from builder.Configuration, so configuration added by test hosts is honoured.
/// </summary>
public static class AuthSetup
{
    public const string LoginRateLimit = "auth-login";
    public const string RefreshRateLimit = "auth-refresh";

    private const int MinSigningKeyBytes = 32; // HS256

    public static void AddPersonaLabAuth(this IServiceCollection services)
    {
        AddSettings(services);

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<PasswordService>();
        services.AddSingleton<TokenService>();
        services.AddSingleton<IMongoInitializer, AuthDataInitializer>();
        services.AddSingleton<MongoContext>();
        services.AddHostedService<MongoWarmupService>();
        services.AddSingleton<TenantRepository>();
        services.AddSingleton<AuthRepository>();
        services.AddSingleton<SessionValidator>();
        services.AddSingleton<AuthService>();
        services.AddScoped<CurrentUserContext>();
        services.AddScoped<ICurrentUserContext>(sp => sp.GetRequiredService<CurrentUserContext>());

        AddJwtBearer(services);
        AddAuthorization(services);
        AddRateLimiting(services);
    }

    private static void AddSettings(IServiceCollection services)
    {
        services.AddOptions<JwtSettings>()
            .BindConfiguration("JwtSettings")
            .PostConfigure<IConfiguration>((o, config) =>
            {
                o.SigningKey = ValueOrFallback(o.SigningKey, config["JWT_SIGNING_KEY"]);
            })
            .Validate(o => !ConfigPlaceholders.IsUnset(o.SigningKey) &&
                           Encoding.UTF8.GetByteCount(o.SigningKey) >= MinSigningKeyBytes,
                $"JwtSettings:SigningKey (or JWT_SIGNING_KEY) must be set to a random value of at least {MinSigningKeyBytes} bytes.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer) && !string.IsNullOrWhiteSpace(o.Audience),
                "JwtSettings:Issuer and JwtSettings:Audience must not be empty.")
            .Validate(o => o is { AccessTokenMinutes: > 0, RefreshTokenDays: > 0, RefreshReuseGraceSeconds: >= 0 },
                "JwtSettings:AccessTokenMinutes and JwtSettings:RefreshTokenDays must be positive, and " +
                "JwtSettings:RefreshReuseGraceSeconds must not be negative.")
            .ValidateOnStart();

        services.AddOptions<BootstrapGodSettings>()
            .BindConfiguration("BootstrapGodSettings")
            .PostConfigure<IConfiguration>((o, config) =>
            {
                o.Email = ValueOrFallback(o.Email, config["BOOTSTRAP_GOD_EMAIL"]);
                o.Password = ValueOrFallback(o.Password, config["BOOTSTRAP_GOD_PASSWORD"]);
            });

        services.AddOptions<AuthRateLimitSettings>().BindConfiguration("AuthRateLimitSettings");
    }

    /// <summary>The configured value, else the environment variable, else empty. Placeholders count as unset.</summary>
    private static string ValueOrFallback(string value, string? fallback)
    {
        if (!ConfigPlaceholders.IsUnset(value))
        {
            return value;
        }

        return ConfigPlaceholders.IsUnset(fallback) ? string.Empty : fallback!;
    }

    private static void AddJwtBearer(IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtSettings>>((options, jwt) =>
            {
                options.MapInboundClaims = false;
                options.SaveToken = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Value.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Value.Audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = TokenService.CreateKey(jwt.Value),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AppClaims.Name,
                    RoleClaimType = AppClaims.Role
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionValidator>();
                        var userId = context.Principal?.FindFirstValue(AppClaims.Subject);
                        var stamp = context.Principal?.FindFirstValue(AppClaims.SecurityStamp);
                        var tenantId = context.Principal?.FindFirstValue(AppClaims.TenantId);
                        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(stamp) ||
                            !await sessions.IsValidAsync(userId, stamp, tenantId, context.HttpContext.RequestAborted))
                        {
                            context.Fail("The session is no longer valid.");
                        }
                    },
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
                        await context.Response.WriteAsJsonAsync(
                            new ApiError("Authentication is required.", "unauthenticated"));
                    },
                    OnForbidden = async context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        await context.Response.WriteAsJsonAsync(
                            new ApiError("You do not have permission to do this.", "forbidden"));
                    }
                };
            });
    }

    private static void AddAuthorization(IServiceCollection services)
    {
        // Deny by default: endpoints without their own policy still require an authenticated user
        var authenticated = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        var authorization = services.AddAuthorizationBuilder()
            .SetDefaultPolicy(authenticated)
            .SetFallbackPolicy(authenticated);

        foreach (var permission in Permissions.All)
        {
            authorization.AddPolicy(permission, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(AppClaims.Permission, permission));
        }
    }

    private static void AddRateLimiting(IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimit, http => PerClientIp(http, s => s.LoginPermitPerMinute));
            options.AddPolicy(RefreshRateLimit, http => PerClientIp(http, s => s.RefreshPermitPerMinute));
            options.OnRejected = async (context, ct) =>
            {
                var response = context.HttpContext.Response;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter =
                        Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                await response.WriteAsJsonAsync(
                    new ApiError("Too many attempts. Please try again later.", "rate_limited"), ct);
            };
        });
    }

    // Uses the connection address. X-Forwarded-For is not trusted: behind a reverse proxy, configure
    // ForwardedHeaders with the known proxies, otherwise all clients share one bucket.
    private static RateLimitPartition<string> PerClientIp(HttpContext http, Func<AuthRateLimitSettings, int> permits)
    {
        var settings = http.RequestServices.GetRequiredService<IOptions<AuthRateLimitSettings>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, permits(settings)),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    }
}
