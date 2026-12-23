using MongoDB.Driver;
using Personalities.Api.Models;

namespace Personalities.Api.Repositories;

/// <summary>Turns storage failures into JSON errors without leaking exception details.</summary>
public class MongoUnavailableMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<MongoUnavailableMiddleware> _logger;

    public MongoUnavailableMiddleware(RequestDelegate next, ILogger<MongoUnavailableMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (IsUnavailable(ex) && !context.Response.HasStarted)
        {
            _logger.LogWarning("Request failed because MongoDB is unavailable ({ExceptionType}).", ex.GetType().Name);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(
                new ApiError("The database is temporarily unavailable.", "database_unavailable"));
        }
        catch (TenantBusyException) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(
                new ApiError("Another user change is in progress for this tenant. Try again.", "tenant_busy"));
        }
    }

    // Only transient conditions: unreachable server, exhausted connection pool, primary election or node restart.
    // Other server errors (duplicate key, rejected command, query timeout) are real failures and stay 500.
    private static bool IsUnavailable(Exception ex) =>
        ex is MongoUnavailableException or MongoConnectionException or MongoConnectionPoolPausedException
            or MongoWaitQueueFullException or MongoNotPrimaryException or MongoNodeIsRecoveringException ||
        ex is TimeoutException && ex.Source == "MongoDB.Driver";
}
