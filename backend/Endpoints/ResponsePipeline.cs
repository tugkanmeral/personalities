using Personalities.Api.Models;

namespace Personalities.Api.Endpoints;

public static class ResponsePipeline
{
    /// <summary>API responses carry tokens and tenant data, so no browser or proxy may keep them.</summary>
    public static void UseNoStoreForApi(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    return Task.CompletedTask;
                });
            }

            return next(context);
        });

    /// <summary>
    /// Gives every failure outside a handler the usual { error, code } body: unhandled exceptions, unknown routes and
    /// requests the framework rejects (unreadable JSON, wrong method or content type, oversized body). Exceptions are
    /// logged here in every environment and never reach the developer exception page, which would print request
    /// headers with tokens. Responses that already have a body are untouched.
    /// </summary>
    public static void UseErrorBodies(this IApplicationBuilder app)
    {
        app.UseExceptionHandler(errorApp => errorApp.Run(context => context.Response.WriteAsJsonAsync(
            new ApiError("Something went wrong on the server. Please try again.", "internal_error"))));

        app.UseStatusCodePages(async context =>
        {
            var response = context.HttpContext.Response;
            var error = response.StatusCode switch
            {
                StatusCodes.Status400BadRequest =>
                    new ApiError("The request is not valid.", "invalid_request"),
                StatusCodes.Status404NotFound =>
                    new ApiError("The requested address does not exist.", "not_found"),
                StatusCodes.Status405MethodNotAllowed =>
                    new ApiError("This method is not supported here.", "method_not_allowed"),
                StatusCodes.Status413PayloadTooLarge =>
                    new ApiError("The request body is too large.", "request_too_large"),
                StatusCodes.Status415UnsupportedMediaType =>
                    new ApiError("The request body must be JSON.", "unsupported_media_type"),
                _ => null
            };

            if (error != null)
            {
                await response.WriteAsJsonAsync(error);
            }
        });
    }
}
