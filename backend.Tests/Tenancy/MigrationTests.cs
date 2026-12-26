using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Tenancy;

/// <summary>The one-time move of a single-tenant database, and the first start on an empty one.</summary>
public sealed class MigrationTests : IAsyncLifetime
{
    private const string SessionsMarker = "2026-12-multitenant-v1-sessions";
    private const string GodId = "legacy-god";
    private static readonly DateTime Past = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly string Backend =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend"));

    private static readonly Dictionary<string, string?> NoGod = new()
    {
        ["BootstrapGodSettings:Email"] = "", ["BootstrapGodSettings:Password"] = ""
    };

    private readonly TestSecrets _secrets = new();
    private readonly TestDatabase _database = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _database.DisposeAsync();

    // ================= LEGACY DATA =================

    /// <summary>A document as the single-tenant version stored it: the current shape without the new fields.</summary>
    private static BsonDocument Legacy(BsonDocument document, params string[] newFields)
    {
        foreach (var field in newFields)
        {
            document.Remove(field);
        }

        return document;
    }

    private static BsonDocument LegacyPersona(string id, BsonValue labels, params BsonValue[] facts)
    {
        var document = Legacy(
            new PersonaCharacter { Id = id, Name = $"Name of {id}", CreatedAtUtc = Past, UpdatedAtUtc = Past }.ToBsonDocument(),
            "Scope", "TenantId", "CreatedByUserId", "SourceTemplatePersonaId");
        document["Labels"] = labels;
        document["MemoryFacts"] = new BsonArray(facts);
        return document;
    }

    private static BsonDocument LegacyFact(string id, string text, bool confidential = false) => Legacy(
        new PersonaMemoryFact { Id = id, Fact = text, IsConfidential = confidential, CreatedAtUtc = Past }.ToBsonDocument(),
        "OwnerUserId");

    private static async Task InsertLegacyDataAsync(TestDatabase database, bool god = true)
    {
        await database.Personas.InsertManyAsync(
        [
            LegacyPersona("labelled", new BsonArray { "Türkiye İstanbul", "other-group" },
                LegacyFact("f1", "Likes tea"), LegacyFact("f2", " likes TEA", confidential: true), LegacyFact("f3", "Has a cat"),
                5, new BsonDocument("Fact", 3)),
            LegacyPersona("unlabelled", new BsonArray(), LegacyFact("f4", "Likes tea")),
            LegacyPersona("null-labels", BsonNull.Value),
            new BsonDocument { { "_id", "minimal" }, { "Name", "Name of minimal" } },
            new BsonDocument { { "_id", "broken-name" }, { "Name", new BsonArray { 1 } } },
            new BsonDocument { { "_id", "broken-age" }, { "Demographics", new BsonDocument("Age", "old") } }
        ]);
        await database.Chats.InsertManyAsync(new[] { "chat-1", "chat-2" }.Select(id => Legacy(
            new ChatSession { Id = id, Title = "Legacy chat", CreatedAtUtc = Past, UpdatedAtUtc = Past }.ToBsonDocument(),
            "TenantId", "OwnerUserId", "Revision")));
        await database.Arena.InsertOneAsync(Legacy(
            new ArenaAskResponse { SessionId = "arena-1", CreatedAtUtc = Past }.ToBsonDocument(), "TenantId", "OwnerUserId"));
        foreach (var (collection, field, name) in new[]
                 {
                     (database.Personas, "UpdatedAtUtc", "ix_personas_updatedAtUtc_desc"),
                     (database.Personas, "Labels", "ix_personas_labels_updatedAtUtc_desc"),
                     (database.Chats, "UpdatedAtUtc", "ix_chatSessions_updatedAtUtc_desc"),
                     (database.Chats, "ParticipantPersonaIds", "ix_chatSessions_participant_updatedAtUtc_desc"),
                     (database.Arena, "CreatedAtUtc", "ix_arenaSessions_createdAtUtc_desc")
                 })
        {
            await collection.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                new BsonDocument(field, -1), new CreateIndexOptions { Name = name }));
        }

        if (god)
        {
            await database.Users.InsertOneAsync(
                new AppUser { Id = GodId, Role = Roles.God, EmailNormalized = "god@example.test", PasswordHash = "none" });
        }
    }

    private Task<ApiFactory> StartHostAsync(
        TestDatabase? database = null, IReadOnlyDictionary<string, string?>? overrides = null) =>
        new ApiFactory((database ?? _database).Settings.DatabaseName, _secrets, overrides).StartAsync();

    /// <summary>Everything the migration writes, without the times at which it ran.</summary>
    private static async Task<string> SnapshotAsync(TestDatabase database, bool seeded = false)
    {
        var parts = new List<string>();
        foreach (var (collection, timed) in new[]
                 {
                     (database.Personas, seeded), (database.Memories, false), (database.Chats, false), (database.Arena, false),
                     (database.Db.GetCollection<BsonDocument>(database.Settings.PersonaPackagesCollectionName), true),
                     (database.Markers, true)
                 })
        {
            var name = collection.CollectionNamespace.CollectionName;
            foreach (var document in await collection.Find(new BsonDocument()).Sort(new BsonDocument("_id", 1)).ToListAsync())
            {
                parts.Add($"{name} {(timed ? Legacy(document, "CreatedAtUtc", "UpdatedAtUtc", "AppliedAtUtc") : document)}");
            }

            parts.AddRange((await database.IndexesAsync(name)).Select(i => $"{name} index {i["name"]}").Order());
        }

        return string.Join('\n', parts);
    }

    // ================= MIGRATION =================

    [Fact]
    public async Task LegacyDatabase_IsMovedToThePlatform()
    {
        await InsertLegacyDataAsync(_database);
        await using var host = await StartHostAsync();

        var personas = await _database.Personas.Find(new BsonDocument("Scope", "global")).ToListAsync();
        Assert.Equal(
            [
                "labelled: turkiye-istanbul,other-group", "minimal: starter-pack", "null-labels: starter-pack",
                "unlabelled: starter-pack"
            ],
            personas.Select(p => $"{p["_id"]}: {string.Join(',', p["Labels"].AsBsonArray)}").Order());
        Assert.All(personas, p =>
        {
            Assert.True(p["TenantId"].IsBsonNull);
            Assert.False(p.Contains("MemoryFacts"));
        });

        var packages = await _database.Packages.Find(FilterDefinition<PersonaPackage>.Empty).ToListAsync();
        Assert.Equal(["other-group", "starter-pack", "turkiye-istanbul"], packages.Select(p => p.Id).Order());
        Assert.All(packages, p => Assert.True(p.IsPublished && p.DisplayName.Length > 0));

        // Of two equal facts the confidential one counts; unreadable facts are dropped
        var memories = await _database.Memories.Find(new BsonDocument()).ToListAsync();
        Assert.Equal(["labelled: Has a cat False", "labelled: likes TEA True", "unlabelled: Likes tea False"],
            memories.Select(m => $"{m["PersonaId"]}: {m["Fact"]} {m["IsConfidential"].AsBoolean}").Order(StringComparer.Ordinal));
        Assert.All(memories, m => Assert.True(m["TenantId"] == "platform" && m["OwnerUserId"].IsBsonNull));

        foreach (var session in (await _database.Chats.Find(new BsonDocument()).ToListAsync())
                 .Append(await _database.Arena.Find(new BsonDocument()).SingleAsync()))
        {
            Assert.Equal(("platform", GodId), (session["TenantId"].AsString, session["OwnerUserId"].AsString));
        }

        // Unreadable personas stay hidden, are reported, and do not break the lists
        Assert.Equal(2, await _database.Personas.CountDocumentsAsync(new BsonDocument("Scope", new BsonDocument("$exists", false))));
        foreach (var broken in new[] { "broken-name", "broken-age" })
        {
            Assert.Contains($"Persona {broken} is malformed", host.Logs.AllText);
        }

        // Migrated data is usable
        var client = host.CreateApiClient();
        var god = new TokenForge(_secrets, await _database.Users.Find(x => x.Id == GodId).SingleAsync()).Sign();
        Assert.Equal(4, (await client.GetAsync("/api/personas", god)).Json.GetArrayLength());
        Assert.Equal(2, (await client.GetAsync("/api/chat/sessions", god)).Json.GetArrayLength());
        ApiAssert.Ok(await client.SendAsync(HttpMethod.Post, "/api/personas", new { id = "minimal", name = "Edited" }, god));
        ApiAssert.Ok(await client.GetAsync("/api/dashboard/token-usage", god));
        Assert.DoesNotContain(await _database.IndexesAsync(_database.Settings.PersonasCollectionName),
            i => i["name"] == "ix_personas_updatedAtUtc_desc");
    }

    /// <summary>
    /// Every restart gets exactly one more change done before it is interrupted, so the sequence passes through every
    /// state a crash can leave behind.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedAfterEveryChange_EndsInTheSameState(bool legacy)
    {
        await using var reference = new TestDatabase();
        if (legacy)
        {
            await Task.WhenAll(InsertLegacyDataAsync(reference), InsertLegacyDataAsync(_database));
        }

        await Initializer(reference).InitializeAsync(reference.Db, default);
        var expected = await SnapshotAsync(reference, seeded: !legacy);

        CancellationTokenSource crash = new();
        var settings = MongoClientSettings.FromConnectionString(_database.Settings.ConnectionString);
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandSucceededEvent>(e =>
        {
            if (ChangedSomething(e))
            {
                crash.Cancel();
            }
        });
        var db = new MongoClient(settings).GetDatabase(_database.Settings.DatabaseName);

        var crashes = 0;
        for (; crashes < 60; crashes++)
        {
            crash = new CancellationTokenSource();
            try
            {
                await Initializer(_database).InitializeAsync(db, crash.Token);
            }
            catch (OperationCanceledException)
            {
            }

            if (!crash.IsCancellationRequested)
            {
                break; // nothing left to do
            }
        }

        Assert.InRange(crashes, legacy ? 20 : 11, 59);
        Assert.Equal(expected, await SnapshotAsync(_database, seeded: !legacy));
    }

    private static bool ChangedSomething(CommandSucceededEvent e) => e.CommandName switch
    {
        "insert" => e.Reply["n"].ToInt32() > 0,
        "update" => e.Reply["nModified"].ToInt32() > 0,
        "createIndexes" => e.Reply["numIndexesAfter"].ToInt32() > e.Reply["numIndexesBefore"].ToInt32(),
        "dropIndexes" => true,
        _ => false
    };

    private static PersonaDataInitializer Initializer(TestDatabase database) => new(
        Options.Create(database.Settings),
        new PersonaCompilerService(new BackendEnvironment()),
        new BackendEnvironment(),
        NullLogger<PersonaDataInitializer>.Instance);

    private sealed class BackendEnvironment : IWebHostEnvironment
    {
        public string ContentRootPath { get; set; } = Backend;
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ApplicationName { get; set; } = "";
        public string EnvironmentName { get; set; } = "";
    }

    [Fact]
    public async Task TwoHostsStartingTogether_EndInTheSameState()
    {
        await using var reference = new TestDatabase();
        await Task.WhenAll(InsertLegacyDataAsync(reference), InsertLegacyDataAsync(_database));
        await using var single = await StartHostAsync(reference);

        var hosts = await Task.WhenAll(StartHostAsync(), StartHostAsync());
        foreach (var host in hosts)
        {
            await host.DisposeAsync();
        }

        Assert.Equal(await SnapshotAsync(reference), await SnapshotAsync(_database));
    }

    [Fact]
    public async Task WithoutGod_SessionsWait_UntilOneExists()
    {
        await InsertLegacyDataAsync(_database, god: false);
        var notMigrated = new BsonDocument("TenantId", new BsonDocument("$exists", false));

        await using (var host = await StartHostAsync(overrides: NoGod))
        {
            Assert.Contains("no god user exists to own them", host.Logs.AllText);
            Assert.Equal(2, await _database.Chats.CountDocumentsAsync(notMigrated));
            Assert.Null(await TenancyFixture.StoredAsync(_database.Markers, SessionsMarker));
            Assert.Equal(4, await _database.Personas.CountDocumentsAsync(new BsonDocument("Scope", "global")));
        }

        await using (await StartHostAsync())
        {
            var god = await _database.Users.Find(x => x.Role == Roles.God).SingleAsync();
            Assert.Equal(2, await _database.Chats.CountDocumentsAsync(new BsonDocument("OwnerUserId", god.Id)));
            Assert.Equal(1, await _database.Arena.CountDocumentsAsync(new BsonDocument("OwnerUserId", god.Id)));
            Assert.NotNull(await TenancyFixture.StoredAsync(_database.Markers, SessionsMarker));
        }
    }

    // ================= SEEDS =================

    [Fact]
    public async Task FreshDatabase_IsSeededOnce_AndNoLocalFilesAreWritten()
    {
        // A content root of its own, to see what the application writes there
        var root = Directory.CreateTempSubdirectory("personalab-tests-").FullName;
        try
        {
            foreach (var folder in new[] { "Seeds", "Prompts" })
            {
                Directory.CreateDirectory(Path.Combine(root, folder));
                foreach (var file in Directory.GetFiles(Path.Combine(Backend, folder)))
                {
                    File.Copy(file, Path.Combine(root, folder, Path.GetFileName(file)));
                }
            }

            var settings = new Dictionary<string, string?>
            {
                ["contentRoot"] = root, ["MongoDbSettings:ConnectionString"] = _database.Settings.ConnectionString
            };
            await using (var host = await StartHostAsync(overrides: settings))
            {
                Assert.Equal(root, host.Get<IWebHostEnvironment>().ContentRootPath.TrimEnd('/'));
                var seeds = await _database.Personas.Find(new BsonDocument()).ToListAsync();
                Assert.Equal(3, seeds.Count);
                Assert.All(seeds, s => Assert.Equal(("global", new BsonArray { "starter-pack" }), (s["Scope"].AsString, s["Labels"].AsBsonArray)));
                var package = await _database.Packages.Find(FilterDefinition<PersonaPackage>.Empty).SingleAsync();
                Assert.Equal(("starter-pack", true, true), (package.Id, package.IsPublished, package.IsDefaultIncluded));

                var client = host.CreateApiClient();
                var god = (await client.LoginAsync(_secrets.GodEmail, _secrets.GodPassword)).AccessToken;
                foreach (var seed in seeds)
                {
                    Assert.Equal(System.Net.HttpStatusCode.NoContent, (await client.SendAsync(
                        HttpMethod.Delete, $"/api/personas/{seed["_id"]}", token: god)).Status);
                }
            }

            await using (await StartHostAsync(overrides: settings))
            {
                Assert.Equal(0, await _database.Personas.CountDocumentsAsync(new BsonDocument()));
            }

            Assert.Equal(["Prompts", "Seeds"], Directory.GetFileSystemEntries(root).Select(Path.GetFileName).Order());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SeedDeletedBeforeTheUpgrade_IsNotBroughtBack()
    {
        // The usual old database: the seed personas under their fixed ids, one of them deleted by the user
        await _database.Personas.InsertManyAsync(
            [LegacyPersona("seed-ethan-35", new BsonArray()), LegacyPersona("seed-arthur-58", new BsonArray())]);

        await using var host = await StartHostAsync();

        Assert.Equal(["seed-arthur-58", "seed-ethan-35"],
            (await _database.Personas.Find(new BsonDocument()).ToListAsync()).Select(p => p["_id"].AsString).Order());
    }
}
