using Personalities.Api.Auth;

namespace Personalities.Api.Tests.Unit;

public class PermissionsTests
{
    private static readonly string[] GodOnly =
        ["packages:publish", "personas:inspect", "system:llm-config", "tenants:impersonate", "tenants:manage"];

    private static readonly string[] Manager =
    [
        "arena:use", "chat:use", "dashboard:read", "memories:manage", "packages:toggle",
        "personas:clone", "personas:read", "personas:write", "users:manage"
    ];

    private static readonly string[] User = ["arena:use", "chat:use", "personas:read"];

    [Fact]
    public void RoleSets_MatchTheSpec()
    {
        Assert.Equal(Manager.Concat(GodOnly).Order(StringComparer.Ordinal), Permissions.Resolve("god", null, null));
        Assert.Equal(Manager, Permissions.Resolve("manager", null, null));
        Assert.Equal(User, Permissions.Resolve("user", null, null));
        Assert.Equal(GodOnly, Permissions.GodOnly.Order(StringComparer.Ordinal));
        Assert.Equal(Manager.Concat(GodOnly).ToHashSet(), Permissions.All.ToHashSet());
    }

    [Theory]
    [InlineData("")]
    [InlineData("God")]
    [InlineData("admin")]
    public void UnknownRole_GetsNothing_EvenWithExtras(string role) =>
        Assert.Empty(Permissions.Resolve(role, ["personas:read", "tenants:manage"], null));

    [Theory]
    [InlineData("user")]
    [InlineData("manager")]
    public void GodOnlyExtras_AreIgnoredForOthers(string role) =>
        Assert.Equal(Permissions.Resolve(role, null, null), Permissions.Resolve(role, GodOnly, null));

    [Fact]
    public void Extras_AreAdded_WithoutDuplicatesOrUnknownStrings() =>
        Assert.Equal(
            ["arena:use", "chat:use", "dashboard:read", "personas:read"],
            Permissions.Resolve("user", ["dashboard:read", "dashboard:read", "chat:use", "nope", "Users:Manage"], null));

    [Fact]
    public void Revoked_WinsOverRoleAndExtra() =>
        Assert.Equal(
            ["arena:use", "personas:read"],
            Permissions.Resolve("user", ["dashboard:read"], ["dashboard:read", "chat:use", "nope"]));

    [Fact]
    public void God_CannotBeRestricted() =>
        Assert.Equal(Permissions.All.Count, Permissions.Resolve("god", null, Permissions.All).Count);
}
