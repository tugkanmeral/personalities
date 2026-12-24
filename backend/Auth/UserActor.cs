using Personalities.Api.Models;

namespace Personalities.Api.Auth;

/// <summary>
/// Who changes a user account. Nobody may create, change or take over an account with more rights than their own,
/// or a manager could regain permissions god has revoked.
/// </summary>
public sealed record UserActor(string UserId, IReadOnlySet<string> Permissions)
{
    public bool Covers(AppUser user) => Covers(user.Role, user.ExtraPermissions, user.RevokedPermissions);

    public bool Covers(string role, IEnumerable<string>? extra, IEnumerable<string>? revoked) =>
        Auth.Permissions.Resolve(role, extra, revoked).All(Permissions.Contains);
}

public static class UserActorExtensions
{
    public static UserActor ToActor(this ICurrentUserContext user) =>
        new(user.UserId, Permissions.All.Where(user.Has).ToHashSet());
}
