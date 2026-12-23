using Personalities.Api.Models;

namespace Personalities.Api.Endpoints;

public static class RequestErrorBodies
{
    /// <summary>
    /// Gives requests rejected by the framework before the handler runs (unreadable JSON, wrong content type,
    /// oversized body) the usual { error, code } body. Responses that already have a body are untouched.
    /// </summary>
    public static void UseRequestErrorBodies(this IApplicationBuilder app) =>
        app.UseStatusCodePages(async context =>
        {
            var response = context.HttpContext.Response;
            var error = response.StatusCode switch
            {
                StatusCodes.Status400BadRequest =>
                    new ApiError("The request is not valid.", "invalid_request"),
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
