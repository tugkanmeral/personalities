using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Personalities.Api.Models;

public static class TenantStatus
{
    public const string Active = "Active";
    public const string Suspended = "Suspended";
}

public static class SystemTenant
{
    /// <summary>Id and slug of the tenant god works in when no customer tenant is selected.</summary>
    public const string Id = "platform";
}

[BsonIgnoreExtraElements]
public class Tenant
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Status { get; set; } = TenantStatus.Active;
    public string Plan { get; set; } = string.Empty;
    public List<string> AllowedPackageKeys { get; set; } = new();
    public List<string> EnabledPackageKeys { get; set; } = new();

    /// <summary>Limit on active users. 0 = unlimited.</summary>
    public int MaxUsers { get; set; }

    /// <summary>0 = unlimited.</summary>
    public int MaxCustomPersonas { get; set; }

    public bool IsSystem { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Short lease serializing user changes in the tenant. Update tenants with $set, never by replacing the
    /// document, or a held lease is lost. Never expose it in responses.
    /// </summary>
    [BsonIgnoreIfNull]
    public TenantUserLock? UserLock { get; set; }
}

[BsonIgnoreExtraElements]
public class TenantUserLock
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

/// <summary>A publishable set of global personas: every global persona whose Labels contain Id.</summary>
[BsonIgnoreExtraElements]
public class PersonaPackage
{
    /// <summary>The kebab-case persona label.</summary>
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public bool IsDefaultIncluded { get; set; }
    public string? CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
