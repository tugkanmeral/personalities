using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Tenancy;

/// <summary>Memories are shared inside a tenant and never cross its border, even for a persona that others use too.</summary>
[Collection(TenancyFixture.Name)]
public class MemoryIsolationTests
{
    private readonly TenancyFixture _app;

    public MemoryIsolationTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private PersonaMemoryRepository Repository => _app.Host.Get<PersonaMemoryRepository>();

    private static TenantScope Scope(string tenantId, string userId = "test-user") => new(tenantId, userId, false, false);

    private async Task<List<PersonaMemoryFact>> FactsAsync(string tenantId, string persona, string userId = "test-user") =>
        (await Repository.GetForPersonasAsync(Scope(tenantId, userId), [persona], default))[persona].ToList();

    [Fact]
    public async Task LearnedFact_IsSharedInTheTenant_AndNowhereElse()
    {
        var package = await _app.AddPackageAsync();
        var persona = await _app.AddGlobalPersonaAsync(package);
        var (a, b) = (await _app.AddTenantAsync([package]), await _app.AddTenantAsync([package]));
        var owner = await _app.AddUserAsync(a);
        var document = await TenancyFixture.StoredAsync(_app.Database.Personas, persona);

        _app.Llm.Reply = _ => Task.FromResult(LlmStub.Say("Noted.", "The user owns a FALCON."));
        var chat = await _app.StartChatAsync(owner, [persona]);
        var turn = await _app.SayAsync(owner, chat, "I own a falcon");
        ApiAssert.Ok(turn);
        Assert.False(turn.Json.TryGetProperty("newlyLearnedFacts", out _));
        Assert.Equal(chat, Assert.Single(await FactsAsync(a, persona, owner.UserId)).SourceSessionId);

        foreach (var caller in new[] { owner, await _app.AddUserAsync(a), await _app.AddUserAsync(a, Roles.Manager), _app.God.In(a) })
        {
            var fact = Assert.Single((await _app.ReadAsync(caller, $"/api/personas/{persona}")).Items("memoryFacts"));
            Assert.Equal("The user owns a FALCON.", fact.Text("fact"));
            Assert.Equal(owner.UserId, fact.Text("ownerUserId"));
            if (caller.UserId == _app.God.UserId)
            {
                Assert.Equal("", fact.Text("sourceSessionId")); // not even god learns whose chat it was
            }
            else
            {
                Assert.False(fact.TryGetProperty("sourceSessionId", out _));
            }

            Assert.False(fact.TryGetProperty("tenantId", out _));
        }

        foreach (var caller in new[] { await _app.AddUserAsync(b, Roles.Manager), _app.God.In(b), _app.God })
        {
            foreach (var path in new[] { $"/api/personas/{persona}", "/api/personas" })
            {
                Assert.DoesNotContain("FALCON", (await _app.GetAsync(caller, path)).Body);
            }
        }

        // The shared document must not even show that somebody talked to the persona
        Assert.Equal(document, await TenancyFixture.StoredAsync(_app.Database.Personas, persona));

        // God's own facts say where they come from
        var gods = await _app.StartChatAsync(_app.God.In(b), [persona]);
        var learned = await _app.SayAsync(_app.God.In(b), gods, "Me too");
        ApiAssert.Ok(learned);
        Assert.Equal(gods, Assert.Single(learned.Json.Items("newlyLearnedFacts")).Text("sourceSessionId"));
        Assert.Equal(gods, Assert.Single((await _app.ReadAsync(_app.God.In(b), $"/api/personas/{persona}")).Items("memoryFacts")).Text("sourceSessionId"));

        // God saves the persona while memories exist
        ApiAssert.Ok(await _app.PostAsync(_app.God, "/api/personas", new { id = persona, name = "Edited", labels = new[] { package } }));
        Assert.Equal(0, await _app.Database.Personas.CountDocumentsAsync(new BsonDocument("MemoryFacts", new BsonDocument("$exists", true))));
        Assert.Single(await FactsAsync(a, persona));
    }

    [Fact]
    public async Task GroupChat_GivesPublicFactsToWitnesses_InTheSameTenantOnly()
    {
        var package = await _app.AddPackageAsync();
        var (a, b) = (await _app.AddTenantAsync([package]), await _app.AddTenantAsync([package]));
        var owner = await _app.AddUserAsync(a);
        var speaker = await _app.AddPersonaAsync(_app.God, "Speaker", package);
        var witness = await _app.AddPersonaAsync(_app.God, "Witness", package);
        var chat = await _app.StartChatAsync(owner, [speaker, witness]);

        async Task SayAsync(string fact, bool confidential)
        {
            _app.Llm.Reply = _ => Task.FromResult(LlmStub.Say("Noted.", fact, confidential));
            ApiAssert.Ok(await _app.SayAsync(owner, chat, "Speaker only", targetPersonaIds: [speaker]));
        }

        await SayAsync("The user likes sailing.", confidential: false);
        await SayAsync("The user is afraid of water.", confidential: true);

        Assert.Equal(["The user likes sailing.", "The user is afraid of water."],
            (await FactsAsync(a, speaker)).Select(f => f.Fact));
        var seen = Assert.Single(await FactsAsync(a, witness));
        Assert.Equal(("The user likes sailing.", "group", owner.UserId), (seen.Fact, seen.SourceMode, seen.OwnerUserId));
        Assert.Contains("Speaker", seen.SourceContextLabel);

        foreach (var elsewhere in new[] { b, SystemTenant.Id })
        {
            Assert.Empty(await FactsAsync(elsewhere, speaker));
            Assert.Empty(await FactsAsync(elsewhere, witness));
        }
    }

    [Fact]
    public async Task ParallelLearning_KeepsOneCopy_AndTheTwentyBestFacts()
    {
        var (tenant, other) = (await _app.AddTenantAsync(), await _app.AddTenantAsync());
        var persona = Guid.NewGuid().ToString("N");

        Task<PersonaMemoryFact?> AddAsync(string fact, bool confidential = false, int age = 0, string? to = null) =>
            Repository.AddAsync(Scope(to ?? tenant), persona, new PersonaMemoryFact
            {
                Fact = fact, IsConfidential = confidential, CreatedAtUtc = DateTime.UtcNow.AddMinutes(-age)
            });

        await AddAsync("The same fact", to: other);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            AddAsync(i % 2 == 0 ? "The same fact" : "  the SAME fact ", confidential: i == 3)));
        Assert.True(Assert.Single(await FactsAsync(tenant, persona)).IsConfidential); // once a secret, always a secret

        // The five oldest are confidential and must survive; then the newest fourteen general ones
        await Task.WhenAll(Enumerable.Range(0, 30).Select(i => AddAsync($"Fact {i}", confidential: i < 5, age: 100 - i)));
        Assert.Equal(
            Enumerable.Range(0, 5).Concat(Enumerable.Range(16, 14)).Select(i => $"Fact {i}").Append("the same fact").Order(),
            (await FactsAsync(tenant, persona)).Select(f => f.Fact == "The same fact" || f.Fact == "the SAME fact" ? "the same fact" : f.Fact).Order());

        // Same persona and same text elsewhere: a document of its own, untouched by all of the above
        Assert.False(Assert.Single(await FactsAsync(other, persona)).IsConfidential);
    }

    [Fact]
    public async Task Delete_OwnFacts_OrAnyWithMemoriesManage()
    {
        var package = await _app.AddPackageAsync();
        var (persona, otherPersona) = (await _app.AddGlobalPersonaAsync(package), await _app.AddGlobalPersonaAsync(package));
        var (a, b) = (await _app.AddTenantAsync([package]), await _app.AddTenantAsync([package]));
        var (owner, colleague) = (await _app.AddUserAsync(a), await _app.AddUserAsync(a));
        var manager = await _app.AddUserAsync(a, Roles.Manager);

        async Task<string> AddFactAsync(string text) =>
            (await Repository.AddAsync(Scope(a, owner.UserId), persona, new PersonaMemoryFact { Fact = text }))!.Id;
        Task<ApiResult> DeleteAsync(Caller caller, string id, string? of = null) =>
            _app.DeleteAsync(caller, $"/api/personas/{of ?? persona}/memories/{id}");

        var fact = await AddFactAsync("One");
        ApiAssert.Error(await DeleteAsync(colleague, fact), HttpStatusCode.Forbidden, "memory_not_owned");
        foreach (var result in new[]
                 {
                     await DeleteAsync(await _app.AddUserAsync(b), fact),
                     await DeleteAsync(await _app.AddUserAsync(b, Roles.Manager), fact),
                     await DeleteAsync(_app.God, fact),
                     await DeleteAsync(manager, fact, of: otherPersona)
                 })
        {
            ApiAssert.Error(result, HttpStatusCode.NotFound, "memory_not_found");
        }

        Assert.Single(await FactsAsync(a, persona));
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(owner, fact)).Status);
        ApiAssert.Error(await DeleteAsync(owner, fact), HttpStatusCode.NotFound, "memory_not_found");

        // Migrated facts have no owner
        var migrated = await AddFactAsync("Two");
        await _app.Database.Memories.UpdateOneAsync(
            new BsonDocument("_id", migrated), Builders<BsonDocument>.Update.Set("OwnerUserId", BsonNull.Value));
        ApiAssert.Error(await DeleteAsync(owner, migrated), HttpStatusCode.Forbidden, "memory_not_owned");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(manager, migrated)).Status);
        Assert.Empty(await FactsAsync(a, persona));
    }

    [Fact]
    public async Task DeletingAPersona_RemovesItsMemories_InEveryTenantThatHasThem()
    {
        var (a, b) = (await _app.AddTenantAsync(), await _app.AddTenantAsync());
        var manager = await _app.AddUserAsync(a, Roles.Manager);
        var (global, own, kept) = (await _app.AddGlobalPersonaAsync(), await _app.AddPersonaAsync(manager), await _app.AddPersonaAsync(manager));
        foreach (var (tenant, persona) in new[] { (a, global), (b, global), (SystemTenant.Id, global), (a, own), (a, kept) })
        {
            await Repository.AddAsync(Scope(tenant), persona, new PersonaMemoryFact { Fact = "Something" });
        }

        Assert.Equal(HttpStatusCode.NoContent, (await _app.DeleteAsync(manager, $"/api/personas/{own}")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await _app.DeleteAsync(_app.God, $"/api/personas/{global}")).Status);

        var left = await _app.Database.Memories
            .Find(new BsonDocument("PersonaId", new BsonDocument("$in", new BsonArray { global, own, kept }))).ToListAsync();
        Assert.Equal(kept, Assert.Single(left)["PersonaId"]);
    }
}
