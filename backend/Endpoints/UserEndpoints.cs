using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;

namespace Personalities.Api.Endpoints;

/// <summary>Users of the effective tenant. God accounts belong to no tenant, so these routes never reach them.</summary>
public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/users", async (ICurrentUserContext user, AuthRepository users, CancellationToken ct) =>
        {
            var list = await users.ListTenantUsersAsync(user.EffectiveTenantId, ct);
            return Results.Ok(list.Select(TenantUserDto.From));
        }).RequirePermission(Permissions.UsersManage);

        app.MapPost("/api/users", async (
            CreateUserRequest request,
            ICurrentUserContext user,
            AuthRepository users,
            PasswordService passwords,
            CancellationToken ct) =>
        {
            if (InputRules.NewAccount(request.Email, request.DisplayName, request.Password) is { } error)
            {
                return error;
            }

            if (!IsTenantRole(request.Role))
            {
                return InvalidRole();
            }

            if (!user.ToActor().Covers(request.Role!, extra: null, revoked: null))
            {
                return InsufficientRights();
            }

            var created = new AppUser
            {
                TenantId = user.EffectiveTenantId,
                Email = request.Email!.Trim(),
                DisplayName = request.DisplayName!.Trim(),
                PasswordHash = passwords.Hash(request.Password!),
                Role = request.Role!
            };
            var result = await users.CreateTenantUserAsync(created, ct);
            return result == CreateUserResult.Ok ? Results.Ok(TenantUserDto.From(created)) : CreateError(result);
        }).RequirePermission(Permissions.UsersManage);

        app.MapPut("/api/users/{id}", async (
            string id,
            UpdateUserRequest request,
            ICurrentUserContext user,
            AuthRepository users,
            SessionValidator sessions,
            CancellationToken ct) =>
        {
            if (!user.IsGod && (request.ExtraPermissions != null || request.RevokedPermissions != null))
            {
                return ApiResults.Error(StatusCodes.Status403Forbidden,
                    "You do not have permission to do this.", "forbidden");
            }

            if ((InputRules.Name("Display name", request.DisplayName) ??
                 InputRules.Flag("Active", request.IsActive)) is { } error)
            {
                return ApiResults.Invalid(error);
            }

            if (!IsTenantRole(request.Role))
            {
                return InvalidRole();
            }

            if ((request.ExtraPermissions ?? []).Concat(request.RevokedPermissions ?? [])
                .Any(permission => !Permissions.IsGrantable(permission)))
            {
                return ApiResults.Invalid("One of the permissions cannot be granted or revoked.", "invalid_permission");
            }

            var change = new TenantUserChange(
                request.DisplayName!.Trim(),
                request.Role!,
                request.IsActive!.Value,
                request.ExtraPermissions?.OfType<string>().Distinct().ToList(),
                request.RevokedPermissions?.OfType<string>().Distinct().ToList());
            try
            {
                var (result, updated) = await users.UpdateTenantUserAsync(
                    user.EffectiveTenantId, id, user.ToActor(), change, ct);
                return result == UpdateUserResult.Ok ? Results.Ok(TenantUserDto.From(updated!)) : UpdateError(result);
            }
            finally
            {
                sessions.InvalidateUser(id); // also when only revoking the refresh tokens failed
            }
        }).RequirePermission(Permissions.UsersManage);

        app.MapPost("/api/users/{id}/reset-password", async (
            string id,
            ResetPasswordRequest request,
            ICurrentUserContext user,
            AuthRepository users,
            PasswordService passwords,
            SessionValidator sessions,
            CancellationToken ct) =>
        {
            if (InputRules.NewPassword(request.NewPassword) is { } error)
            {
                return error;
            }

            if (await users.GetTenantUserAsync(user.EffectiveTenantId, id, ct) is not { } target)
            {
                return UserNotFound();
            }

            if (target.Id == user.UserId)
            {
                return SelfChange("Use the change password dialog for your own password.");
            }

            if (!user.ToActor().Covers(target))
            {
                return InsufficientRights();
            }

            // The stamp guarantees that the rights checked above are still the user's rights
            var updated = await users.TryChangePasswordAsync(
                id, target.SecurityStamp, passwords.Hash(request.NewPassword!), ct);
            if (updated == null)
            {
                return ApiResults.Error(StatusCodes.Status409Conflict,
                    "The account was changed by another request. Try again.", "conflict");
            }

            sessions.InvalidateUser(id);
            await users.RevokeAllForUserAsync(id, CancellationToken.None);
            return Results.Ok(TenantUserDto.From(updated));
        }).RequirePermission(Permissions.UsersManage);

        app.MapDelete("/api/users/{id}", async (
            string id,
            ICurrentUserContext user,
            AuthRepository users,
            SessionValidator sessions,
            CancellationToken ct) =>
        {
            try
            {
                var result = await users.DeactivateTenantUserAsync(user.EffectiveTenantId, id, user.ToActor(), ct);
                return result == UpdateUserResult.Ok ? Results.NoContent() : UpdateError(result);
            }
            finally
            {
                sessions.InvalidateUser(id);
            }
        }).RequirePermission(Permissions.UsersManage);
    }

    public static IResult CreateError(CreateUserResult result) => result switch
    {
        CreateUserResult.EmailInUse => ApiResults.Error(StatusCodes.Status409Conflict,
            "This email address is already in use.", "email_in_use"),
        CreateUserResult.UserLimitReached => UserLimitReached(),
        _ => ApiResults.TenantNotFound()
    };

    private static IResult UpdateError(UpdateUserResult result) => result switch
    {
        UpdateUserResult.SelfChange => SelfChange("You cannot change your own role or access."),
        UpdateUserResult.InsufficientRights => InsufficientRights(),
        UpdateUserResult.LastManager => ApiResults.Error(StatusCodes.Status409Conflict,
            "The tenant needs at least one active manager.", "last_manager"),
        UpdateUserResult.UserLimitReached => UserLimitReached(),
        _ => UserNotFound()
    };

    private static bool IsTenantRole(string? role) => role is Roles.Manager or Roles.User;

    private static IResult InvalidRole() => ApiResults.Invalid("Role must be manager or user.", "invalid_role");

    private static IResult UserNotFound() =>
        ApiResults.Error(StatusCodes.Status404NotFound, "User not found.", "user_not_found");

    private static IResult SelfChange(string message) =>
        ApiResults.Error(StatusCodes.Status409Conflict, message, "self_change");

    private static IResult InsufficientRights() => ApiResults.Error(StatusCodes.Status403Forbidden,
        "This account has more rights than your own.", "insufficient_rights");

    private static IResult UserLimitReached() => ApiResults.Error(StatusCodes.Status409Conflict,
        "The tenant has reached its limit of active users.", "user_limit_reached");
}
