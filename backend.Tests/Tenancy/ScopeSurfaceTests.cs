using System.Reflection;
using Personalities.Api.Auth;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Tests.Tenancy;

public class ScopeSurfaceTests
{
    /// <summary>A method that does not ask whose data it may touch is how the next leak would start.</summary>
    [Theory]
    [InlineData(typeof(PersonaRepository))]
    [InlineData(typeof(ChatRepository))]
    [InlineData(typeof(PersonaMemoryRepository))]
    [InlineData(typeof(DashboardService))]
    public void EveryPublicMethod_StartsWithTheTenant(Type type)
    {
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
        {
            var first = method.GetParameters().FirstOrDefault();
            Assert.True(
                first?.ParameterType == typeof(TenantScope) || first?.Name is "tenantId" or "tenantIds",
                $"{type.Name}.{method.Name} takes no TenantScope or tenant id.");
        });
    }
}
