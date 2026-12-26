using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;

namespace Personalities.Api.Tests.Infrastructure;

public sealed record TestUser(AppUser User, string Password)
{
    public string Id => User.Id;
    public string Email => User.Email;
}

/// <summary>
/// One database and one running application shared by all API tests. Tests stay independent by creating their
/// own tenants and users. Use CreateFactory for a host with other settings on the same database.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Name = "Api";

    /// <summary>Extra settings for the shared host.</summary>
    public IReadOnlyDictionary<string, string?>? Overrides { get; init; }

    /// <summary>Extra services for the shared host.</summary>
    public Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? ConfigureServices { get; init; }

    public TestSecrets Secrets { get; } = new();
    public TestDatabase Database { get; } = new();
    public ApiFactory Factory { get; private set; } = null!;
    public ApiClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        try
        {
            Factory = await CreateFactory(Overrides, ConfigureServices).StartAsync();
            Client = Factory.CreateApiClient();
        }
        catch
        {
            // xunit does not call DisposeAsync when InitializeAsync throws
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (Factory != null)
        {
            await Factory.DisposeAsync();
        }

        await Database.DisposeAsync();
    }

    public ApiFactory CreateFactory(
        IReadOnlyDictionary<string, string?>? overrides = null,
        Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? configureServices = null,
        string environment = "Production") =>
        new(Database.Settings.DatabaseName, Secrets, overrides, configureServices, environment);

    public async Task<ApiResult> LoginGodAsync(ApiClient? client = null)
    {
        var result = await (client ?? Client).LoginAsync(Secrets.GodEmail, Secrets.GodPassword);
        ApiAssert.Ok(result);
        return result;
    }

    public async Task<ApiResult> LoginAsync(TestUser user, ApiClient? client = null)
    {
        var result = await (client ?? Client).LoginAsync(user.Email, user.Password);
        ApiAssert.Ok(result);
        return result;
    }

    public async Task<Tenant> CreateTenantAsync(int maxUsers = 0, string status = TenantStatus.Active)
    {
        var id = Guid.NewGuid().ToString("N");
        var tenant = new Tenant { Id = id, Name = $"Tenant {id[..6]}", Slug = $"t-{id}", MaxUsers = maxUsers, Status = status };
        await Database.Tenants.InsertOneAsync(tenant);
        return tenant;
    }

    /// <summary>Inserted directly, so setup does not depend on the repository methods under test.</summary>
    public async Task<TestUser> CreateUserAsync(string tenantId, string role = Roles.User, Action<AppUser>? configure = null)
    {
        var password = TestSecrets.NewPassword();
        var user = NewUser(tenantId, role);
        user.PasswordHash = Factory.Get<PasswordService>().Hash(password);
        configure?.Invoke(user);
        await Database.Users.InsertOneAsync(user);
        return new TestUser(user, password);
    }

    /// <summary>A real hash of a password nobody knows, for users that never sign in.</summary>
    private static readonly string UnusablePasswordHash = new PasswordService().Hash(TestSecrets.NewPassword());

    public static AppUser NewUser(string tenantId, string role = Roles.User)
    {
        var email = TestSecrets.NewEmail(role);
        return new AppUser
        {
            TenantId = tenantId,
            Email = email,
            EmailNormalized = email,
            DisplayName = $"Test {role}",
            PasswordHash = UnusablePasswordHash,
            Role = role
        };
    }

    public Task<AppUser> GetUserAsync(string id) => Database.Users.Find(x => x.Id == id).SingleAsync();

    public Task SetUserAsync(string id, UpdateDefinition<AppUser> update) =>
        Database.Users.UpdateOneAsync(x => x.Id == id, update);

    public Task SetTenantStatusAsync(string id, string status) =>
        Database.Tenants.UpdateOneAsync(x => x.Id == id, Builders<Tenant>.Update.Set(x => x.Status, status));

    public Task<RefreshToken> GetRefreshTokenAsync(string raw)
    {
        var hash = TokenService.HashRefreshToken(raw);
        return Database.RefreshTokens.Find(x => x.TokenHash == hash).SingleAsync();
    }

    public Task SetRefreshTokenAsync(string raw, UpdateDefinition<RefreshToken> update)
    {
        var hash = TokenService.HashRefreshToken(raw);
        return Database.RefreshTokens.UpdateOneAsync(x => x.TokenHash == hash, update);
    }

    public Task<List<RefreshToken>> GetFamilyAsync(string familyId) =>
        Database.RefreshTokens.Find(x => x.TokenFamilyId == familyId).ToListAsync();
}

[CollectionDefinition(ApiFixture.Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;
