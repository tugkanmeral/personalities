using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Personalities.Api.Auth;
using Personalities.Api.Models;

namespace Personalities.Api.Endpoints;

/// <summary>
/// Properties marked [PlatformOnly] are left out of every answer, unless the route is in the group of MapApi and the
/// caller has system:llm-config. A forgotten route therefore sends too little, never too much.
/// </summary>
public static class PlatformFields
{
    public static void AddPlatformFields(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options =>
        {
            var json = options.SerializerOptions;
            json.TypeInfoResolver = (json.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver())
                .WithAddedModifier(RemovePlatformFields);
        });

    /// <summary>The group for all routes. Handlers must return Results, not plain objects.</summary>
    public static RouteGroupBuilder MapApi(this WebApplication app)
    {
        var configured = app.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var full = new JsonSerializerOptions(configured) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

        return app.MapGroup("").AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var user = context.HttpContext.RequestServices.GetRequiredService<ICurrentUserContext>();
            return result is IValueHttpResult { Value: { } value } && user.Has(Permissions.SystemLlmConfig)
                ? Results.Json(value, full, statusCode: (result as IStatusCodeHttpResult)?.StatusCode)
                : result;
        });
    }

    private static void RemovePlatformFields(JsonTypeInfo type)
    {
        for (var i = type.Properties.Count - 1; i >= 0; i--)
        {
            if (type.Properties[i].AttributeProvider?.IsDefined(typeof(PlatformOnlyAttribute), inherit: false) == true)
            {
                type.Properties.RemoveAt(i);
            }
        }
    }
}
