using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>
/// Every handler turns the caller into a TenantScope once; the repositories only return and change what it allows.
/// </summary>
public static class PersonaEndpoints
{
    public static void MapPersonaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/factors/catalog", (FactorCatalogService catalogService) =>
            Results.Ok(catalogService.GetCatalog())).RequirePermission(Permissions.PersonasWrite);

        app.MapGet("/api/personas", async (
            string? label, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
        {
            var list = await personas.ListVisibleAsync(user.ToScope(), label, ct);
            return Results.Ok(list);
        }).RequirePermission(Permissions.PersonasRead);

        app.MapGet("/api/personas/{id}", async (
            string id, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
        {
            var persona = await personas.GetVisibleAsync(user.ToScope(), id, ct);
            return persona is not null ? Results.Ok(persona) : ApiResults.PersonaNotFound();
        }).RequirePermission(Permissions.PersonasRead);

        app.MapPost("/api/personas", async (
            PersonaInput input, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(input.Name)
                ? ApiResults.Invalid("Persona name is required.")
                : WriteResult(await personas.SaveAsync(user.ToScope(), input, ct)))
            .RequirePermission(Permissions.PersonasWrite);

        app.MapPost("/api/personas/preview-compile", (PersonaInput input, PersonaCompilerService compiler) =>
        {
            var persona = new PersonaCharacter { Id = input.Id ?? string.Empty };
            input.ApplyTo(persona);
            return Results.Ok(compiler.CompilePersona(persona));
        }).RequirePermission(Permissions.PersonasWrite);

        app.MapPost("/api/personas/{id}/clone", async (
            string id, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
            WriteResult(await personas.CloneAsync(user.ToScope(), id, ct)))
            .RequirePermission(Permissions.PersonasClone);

        app.MapDelete("/api/personas/{id}", async (
            string id, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
        {
            var result = await personas.DeleteAsync(user.ToScope(), id, ct);
            return result.Status == PersonaWriteStatus.Ok ? Results.NoContent() : WriteResult(result);
        }).RequirePermission(Permissions.PersonasWrite);

        // Users may delete their own facts, so the route only needs read access; memories:manage is checked inside
        app.MapDelete("/api/personas/{personaId}/memories/{factId}", async (
            string personaId,
            string factId,
            ICurrentUserContext user,
            PersonaRepository personas,
            PersonaMemoryRepository memories,
            CancellationToken ct) =>
        {
            var scope = user.ToScope();
            if (await personas.GetVisibleAsync(scope, personaId, ct) is null)
            {
                return ApiResults.PersonaNotFound();
            }

            return await memories.DeleteAsync(scope, personaId, factId, user.Has(Permissions.MemoriesManage), ct) switch
            {
                MemoryDeleteResult.Ok => Results.NoContent(),
                MemoryDeleteResult.Forbidden => ApiResults.Error(StatusCodes.Status403Forbidden,
                    "You can only delete memories from your own chats.", "memory_not_owned"),
                _ => ApiResults.Error(StatusCodes.Status404NotFound, "Memory not found.", "memory_not_found")
            };
        }).RequirePermission(Permissions.PersonasRead);
    }

    private static IResult WriteResult(PersonaWriteResult result) => result.Status switch
    {
        PersonaWriteStatus.Ok => Results.Ok(result.Persona),
        PersonaWriteStatus.ReadOnly => ApiResults.Error(StatusCodes.Status403Forbidden,
            "You cannot change this persona.", "persona_read_only"),
        PersonaWriteStatus.LimitReached => ApiResults.Error(StatusCodes.Status409Conflict,
            "The tenant has reached its limit of custom personas.", "persona_limit_reached"),
        _ => ApiResults.PersonaNotFound()
    };
}
