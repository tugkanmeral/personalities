using Microsoft.Extensions.Configuration;
using Personalities.Api.Configuration;

namespace Personalities.Api.Tests;

/// <summary>
/// Loads MongoDbSettings for tests from appsettings.json plus environment variables, and refuses any database
/// that is not a dedicated test database.
/// </summary>
public static class TestDatabaseSettings
{
    public const string RequiredPrefix = "PersonalitiesTest_";
    public const int MaxNameLength = 38;

    /// <summary>Uses the database named by the environment; it must be a test database.</summary>
    public static MongoDbSettings Load()
    {
        var settings = Read();
        RequireTestDatabase(settings.DatabaseName);
        return settings;
    }

    /// <summary>Uses the configured connection string with the given test database.</summary>
    public static MongoDbSettings ForDatabase(string databaseName)
    {
        RequireTestDatabase(databaseName);
        var settings = Read();
        settings.DatabaseName = databaseName;
        return settings;
    }

    public static void RequireTestDatabase(string? databaseName)
    {
        if (databaseName == null ||
            databaseName.Length <= RequiredPrefix.Length ||
            databaseName.Length > MaxNameLength ||
            !databaseName.StartsWith(RequiredPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing to use a non-test database. The name must start with '{RequiredPrefix}' and have at " +
                $"most {MaxNameLength} characters (MongoDbSettings__DatabaseName).");
        }
    }

    private static MongoDbSettings Read()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(repoRoot, "backend", "appsettings.json"), optional: false)
            .AddEnvironmentVariables()
            .Build();

        var settings = new MongoDbSettings();
        config.GetSection("MongoDbSettings").Bind(settings);
        return settings;
    }
}
