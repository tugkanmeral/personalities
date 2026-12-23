using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Repositories;

/// <summary>
/// Creates the auth indexes, the system tenant and the first god user. Failures propagate on purpose: running
/// without the unique email index would be a security hole.
/// </summary>
public class AuthDataInitializer : IMongoInitializer
{
    private readonly MongoDbSettings _settings;
    private readonly BootstrapGodSettings _bootstrap;
    private readonly PasswordService _passwords;
    private readonly ILogger<AuthDataInitializer> _logger;

    public AuthDataInitializer(
        IOptions<MongoDbSettings> settings,
        IOptions<BootstrapGodSettings> bootstrap,
        PasswordService passwords,
        ILogger<AuthDataInitializer> logger)
    {
        _settings = settings.Value;
        _bootstrap = bootstrap.Value;
        _passwords = passwords;
        _logger = logger;
    }

    public int Order => 10;

    public async Task InitializeAsync(IMongoDatabase db, CancellationToken ct)
    {
        await EnsureIndexesAsync(db, ct);
        await EnsureSystemTenantAsync(db, ct);
        await EnsureGodUserAsync(db, ct);
    }

    private async Task EnsureIndexesAsync(IMongoDatabase db, CancellationToken ct)
    {
        var tenantKeys = Builders<Tenant>.IndexKeys;
        await db.GetCollection<Tenant>(_settings.TenantsCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<Tenant>(
                tenantKeys.Ascending(x => x.Slug),
                new CreateIndexOptions { Name = "ix_tenants_slug", Unique = true }),
            new CreateIndexModel<Tenant>(
                tenantKeys.Ascending(x => x.Status).Descending(x => x.CreatedAtUtc),
                new CreateIndexOptions { Name = "ix_tenants_status_createdAtUtc_desc" }),
            new CreateIndexModel<Tenant>(
                tenantKeys.Descending(x => x.CreatedAtUtc),
                new CreateIndexOptions { Name = "ix_tenants_createdAtUtc_desc" })
        }, ct);

        var userKeys = Builders<AppUser>.IndexKeys;
        await db.GetCollection<AppUser>(_settings.UsersCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<AppUser>(
                userKeys.Ascending(x => x.EmailNormalized),
                new CreateIndexOptions { Name = "ix_users_emailNormalized", Unique = true }),
            new CreateIndexModel<AppUser>(
                userKeys.Ascending(x => x.TenantId).Descending(x => x.CreatedAtUtc),
                new CreateIndexOptions { Name = "ix_users_tenantId_createdAtUtc_desc" }),
            new CreateIndexModel<AppUser>(
                userKeys.Ascending(x => x.TenantId).Ascending(x => x.Role),
                new CreateIndexOptions { Name = "ix_users_tenantId_role" }),
            new CreateIndexModel<AppUser>(
                userKeys.Ascending(x => x.Role),
                new CreateIndexOptions { Name = "ix_users_role" })
        }, ct);

        var tokenKeys = Builders<RefreshToken>.IndexKeys;
        await db.GetCollection<RefreshToken>(_settings.RefreshTokensCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<RefreshToken>(
                tokenKeys.Ascending(x => x.TokenHash),
                new CreateIndexOptions { Name = "ix_refreshTokens_tokenHash", Unique = true }),
            new CreateIndexModel<RefreshToken>(
                tokenKeys.Ascending(x => x.UserId).Descending(x => x.ExpiresAtUtc),
                new CreateIndexOptions { Name = "ix_refreshTokens_userId_expiresAtUtc_desc" }),
            new CreateIndexModel<RefreshToken>(
                tokenKeys.Ascending(x => x.TokenFamilyId),
                new CreateIndexOptions { Name = "ix_refreshTokens_tokenFamilyId" }),
            // TTL index: MongoDB deletes tokens once they expire
            new CreateIndexModel<RefreshToken>(
                tokenKeys.Ascending(x => x.ExpiresAtUtc),
                new CreateIndexOptions { Name = "ix_refreshTokens_expiresAtUtc", ExpireAfter = TimeSpan.Zero })
        }, ct);

        var packageKeys = Builders<PersonaPackage>.IndexKeys;
        await db.GetCollection<PersonaPackage>(_settings.PersonaPackagesCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<PersonaPackage>(
                packageKeys.Ascending(x => x.IsPublished).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_personaPackages_isPublished_updatedAtUtc_desc" }),
            new CreateIndexModel<PersonaPackage>(
                packageKeys.Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_personaPackages_updatedAtUtc_desc" })
        }, ct);
    }

    private async Task EnsureSystemTenantAsync(IMongoDatabase db, CancellationToken ct)
    {
        var fields = new Tenant
        {
            Id = SystemTenant.Id,
            Name = "Platform",
            Slug = SystemTenant.Id,
            Plan = "system",
            IsSystem = true
        }.ToBsonDocument();
        fields.Remove("_id"); // taken from the filter on insert

        try
        {
            // Uses built-in _id_ unique index
            await db.GetCollection<Tenant>(_settings.TenantsCollectionName).UpdateOneAsync(
                x => x.Id == SystemTenant.Id,
                new BsonDocument("$setOnInsert", fields),
                new UpdateOptions { IsUpsert = true },
                ct);
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            // Another instance inserted it at the same moment
        }
    }

    private async Task EnsureGodUserAsync(IMongoDatabase db, CancellationToken ct)
    {
        var users = db.GetCollection<AppUser>(_settings.UsersCollectionName);

        // Uses ix_users_role
        if (await users.Find(x => x.Role == Roles.God).Limit(1).AnyAsync(ct))
        {
            return;
        }

        if (string.IsNullOrEmpty(_bootstrap.Email) || string.IsNullOrEmpty(_bootstrap.Password))
        {
            _logger.LogWarning(
                "No god user exists and none can be created. Set BootstrapGodSettings:Email and " +
                "BootstrapGodSettings:Password (or BOOTSTRAP_GOD_EMAIL and BOOTSTRAP_GOD_PASSWORD) and restart.");
            return;
        }

        if (!AuthRepository.IsValidEmail(_bootstrap.Email))
        {
            _logger.LogError("God user not created: BootstrapGodSettings:Email is not a valid email address.");
            return;
        }

        if (PasswordService.ValidateNew(_bootstrap.Password) is { } passwordError)
        {
            _logger.LogError("God user not created: BootstrapGodSettings:Password is invalid. {Reason}", passwordError);
            return;
        }

        // Uses ix_users_emailNormalized
        var normalizedEmail = AuthRepository.NormalizeEmail(_bootstrap.Email);
        var existing = await users.Find(x => x.EmailNormalized == normalizedEmail).FirstOrDefaultAsync(ct);
        if (existing != null && existing.Role != Roles.God)
        {
            _logger.LogError("God user not created: BootstrapGodSettings:Email already belongs to a non-god user.");
            return;
        }

        try
        {
            await users.InsertOneAsync(new AppUser
            {
                Email = _bootstrap.Email.Trim(),
                EmailNormalized = normalizedEmail,
                DisplayName = _bootstrap.DisplayName.Trim(),
                PasswordHash = _passwords.Hash(_bootstrap.Password),
                Role = Roles.God
            }, cancellationToken: ct);
            _logger.LogInformation("Created the first god user from BootstrapGodSettings.");
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            // Another instance created it at the same moment
        }
    }
}
