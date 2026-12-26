using System.Collections;
using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Tenancy;

/// <summary>Who sees which persona, and that nothing reveals the others.</summary>
[Collection(TenancyFixture.Name)]
public class PersonaIsolationTests
{
    private readonly TenancyFixture _app;

    public PersonaIsolationTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private PersonaRepository Repository => _app.Host.Get<PersonaRepository>();

    private static TenantScope ManagerScope(string tenantId) => new(tenantId, "test-user", false, true);

    private async Task AssertHiddenAsync(Caller caller, string personaId)
    {
        ApiAssert.Error(await _app.GetAsync(caller, $"/api/personas/{personaId}"),
            HttpStatusCode.NotFound, "persona_not_found");
        Assert.DoesNotContain(personaId, (await _app.GetAsync(caller, "/api/personas")).Body);
    }

    // ================= OTHER TENANTS =================

    /// <summary>Every route that takes a persona id must answer exactly as it does for an id that never existed.</summary>
    [Fact]
    public async Task ForeignPersona_IsIndistinguishableFromAMissingOne()
    {
        var (a, b) = (await _app.AddTenantAsync(), await _app.AddTenantAsync());
        var owner = await _app.AddUserAsync(a, Roles.Manager);
        var foreign = await _app.AddPersonaAsync(owner, "Foreign", "shared-label");
        var missing = Guid.NewGuid().ToString("N");
        var stored = await TenancyFixture.StoredAsync(_app.Database.Personas, foreign);

        var manager = await _app.AddUserAsync(b, Roles.Manager);
        var visible = await _app.AddPersonaAsync(manager, "Visible", "shared-label");
        var user = await _app.AddUserAsync(b);
        foreach (var caller in new[] { manager.In(a), user, _app.God.In(b), _app.God })
        {
            // God's own persona in the platform view, B's in B
            var companion = caller == _app.God ? await _app.AddGlobalPersonaAsync() : visible;
            foreach (var request in new Func<string, Task<ApiResult>>[]
                     {
                         id => _app.DeleteAsync(caller, $"/api/personas/{id}"),
                         id => _app.PostAsync(caller, "/api/personas", new { id, name = "Stolen" })
                     })
            {
                var result = await request(foreign);
                if (caller == user) // refused by the route's permission, whatever the id
                {
                    ApiAssert.Error(result, HttpStatusCode.Forbidden, "forbidden");
                }
                else
                {
                    ApiAssert.Error(result, HttpStatusCode.NotFound, "persona_not_found");
                }

                Assert.Equal((await request(missing)).Body, result.Body);
            }

            foreach (var request in new Func<string, Task<ApiResult>>[]
                     {
                         id => _app.GetAsync(caller, $"/api/personas/{id}"),
                         id => _app.DeleteAsync(caller, $"/api/personas/{id}/memories/some-fact"),
                         id => _app.PostAsync(caller, "/api/arena/ask", new { personaIds = new[] { companion, id }, question = "?" }),
                         id => _app.PostAsync(caller, "/api/chat/sessions", new { personaIds = new[] { companion, id } })
                     })
            {
                var result = await request(foreign);
                ApiAssert.Error(result, HttpStatusCode.NotFound, "persona_not_found");
                Assert.Equal((await request(missing)).Body, result.Body);
            }

            foreach (var path in new[]
                     {
                         "/api/personas", "/api/personas?label=shared-label", $"/api/chat/sessions?personaId={foreign}"
                     })
            {
                Assert.DoesNotContain(foreign, (await _app.GetAsync(caller, path)).Body);
            }
        }

        Assert.Equal(PersonaWriteStatus.NotFound,
            (await Repository.CloneAsync(ManagerScope(b), foreign, default)).Status);
        Assert.Equal(1, (await _app.ReadAsync(_app.God.In(b), "/api/status")).Number("personaCount"));
        Assert.Equal(1, (await _app.ReadAsync(manager, "/api/dashboard/demographics")).Number("totalPersonas"));

        // Nothing was changed, stored or sent to the LLM
        Assert.Equal(stored, await TenancyFixture.StoredAsync(_app.Database.Personas, foreign));
        Assert.Null(await TenancyFixture.StoredAsync(_app.Database.Personas, missing));
        Assert.Equal(0, await _app.Database.Chats.CountDocumentsAsync(new BsonDocument("ParticipantPersonaIds", foreign)));
        Assert.Empty(_app.Llm.Calls);
    }

    // ================= PACKAGES =================

    [Theory]
    [InlineData("allowed")]
    [InlineData("enabled")]
    [InlineData("published")]
    public async Task GlobalPersona_DisappearsAtOnce_WhenItsPackageIsNoLongerActive(string removed)
    {
        var package = await _app.AddPackageAsync();
        var persona = await _app.AddGlobalPersonaAsync(package);
        var tenant = await _app.AddTenantAsync([package]);
        var user = await _app.AddUserAsync(tenant);

        async Task<string[]> SeenAsync() =>
        [
            .. await _app.ListIdsAsync(user, "/api/personas"),
            .. await _app.ListIdsAsync(user, $"/api/personas?label={package}")
        ];
        Assert.Equal([persona, persona], await SeenAsync());

        await (removed switch
        {
            "allowed" => _app.SetTenantAsync(tenant, Builders<Tenant>.Update.Set(x => x.AllowedPackageKeys, [])),
            "enabled" => _app.ClosePackagesAsync(tenant),
            _ => _app.Database.Packages.UpdateOneAsync(
                x => x.Id == package, Builders<PersonaPackage>.Update.Set(x => x.IsPublished, false))
        });

        Assert.Empty(await SeenAsync());
        foreach (var caller in new[] { user, _app.God.In(tenant) })
        {
            await AssertHiddenAsync(caller, persona);
        }

        Assert.Equal(0, (await _app.ReadAsync(_app.God.In(tenant), "/api/status")).Number("personaCount"));
        ApiAssert.Ok(await _app.GetAsync(_app.God, $"/api/personas/{persona}"));
    }

    [Fact]
    public async Task PersonaWithoutScope_IsVisibleToNobody()
    {
        var package = await _app.AddPackageAsync();
        var tenant = await _app.AddTenantAsync([package]);
        var id = await _app.AddGlobalPersonaAsync(package);
        await _app.Database.Personas.UpdateOneAsync(
            new BsonDocument("_id", id), new BsonDocument("$unset", new BsonDocument("Scope", "")));

        foreach (var caller in new[] { await _app.AddUserAsync(tenant, Roles.Manager), _app.God.In(tenant), _app.God })
        {
            await AssertHiddenAsync(caller, id);
        }
    }

    [Fact]
    public async Task ManagerOfThePlatformTenant_DoesNotGetThePlatformView()
    {
        var unlisted = await _app.AddGlobalPersonaAsync(await _app.AddPackageAsync(published: false));
        var manager = await _app.AddUserAsync(SystemTenant.Id, Roles.Manager);
        var own = await _app.AddPersonaAsync(manager, "Platform tenant persona");

        foreach (var caller in new[] { manager, manager.In(SystemTenant.Id) })
        {
            await AssertHiddenAsync(caller, unlisted);
        }

        var forGod = await _app.ListIdsAsync(_app.God, "/api/personas");
        Assert.Contains(unlisted, forGod);
        Assert.Contains(own, forGod);
    }

    [Fact]
    public async Task Tenant_SeesOnlyItsActivePackageKeys_InLabels()
    {
        var active = await _app.AddPackageAsync();
        var (foreign, hidden) = (await _app.AddPackageAsync(), await _app.AddPackageAsync(published: false));
        var persona = await _app.AddGlobalPersonaAsync(active, foreign, hidden, "internal-note");
        var user = await _app.AddUserAsync(await _app.AddTenantAsync([active, hidden]), Roles.Manager);

        Assert.Equal([active], (await _app.ReadAsync(user, $"/api/personas/{persona}")).Texts("labels"));
        foreach (var path in new[] { "/api/personas", "/api/dashboard/demographics" })
        {
            var body = (await _app.GetAsync(user, path)).Body;
            Assert.Contains(active, body);
            Assert.All([foreign, hidden, "internal-note"], label => Assert.DoesNotContain(label, body));
        }

        // Filtering by a hidden label must not confirm that it exists
        Assert.Empty(await _app.ListIdsAsync(user, $"/api/personas?label={foreign}"));
        Assert.Equal(4, (await _app.ReadAsync(_app.God, $"/api/personas/{persona}")).Texts("labels").Length);
    }

    // ================= WRITES =================

    [Fact]
    public async Task OwnershipFieldsInTheBody_AreIgnored()
    {
        var (a, b) = (await _app.AddTenantAsync(), await _app.AddTenantAsync());
        var manager = await _app.AddUserAsync(a, Roles.Manager);

        async Task<BsonDocument> SaveAsync(string? id)
        {
            var result = await _app.PostAsync(manager, "/api/personas", new
            {
                id,
                name = "Injected",
                labels = new[] { "Türkiye / İstanbul" },
                scope = "global",
                tenantId = b,
                createdByUserId = "attacker",
                sourceTemplatePersonaId = "attacker",
                isReadOnly = true,
                memoryFacts = new[] { new { fact = "INJECTED-FACT" } },
                compiledSystemPromptMd = "INJECTED-PROMPT",
                createdAtUtc = "2001-01-01T00:00:00Z"
            });
            ApiAssert.Ok(result);
            Assert.False(result.Json.Flag("isReadOnly"));
            Assert.False(result.Json.TryGetProperty("memoryFacts", out _));
            Assert.Empty((await _app.ReadAsync(manager, $"/api/personas/{result.Json.Text("id")}")).Items("memoryFacts"));
            return (await TenancyFixture.StoredAsync(_app.Database.Personas, result.Json.Text("id")))!;
        }

        var created = await SaveAsync(null);
        var updated = await SaveAsync(created["_id"].AsString);

        Assert.Equal(created["_id"], updated["_id"]);
        foreach (var stored in new[] { created, updated })
        {
            Assert.Equal("tenant", stored["Scope"]);
            Assert.Equal(a, stored["TenantId"]);
            Assert.Equal(manager.UserId, stored["CreatedByUserId"]);
            Assert.True(stored["SourceTemplatePersonaId"].IsBsonNull);
            Assert.True(stored["CreatedAtUtc"].ToUniversalTime().Year > 2001);
            Assert.Equal(new BsonArray { "turkiye-istanbul" }, stored["Labels"]);
            Assert.DoesNotContain("INJECTED-", stored.ToString());
            Assert.False(stored.Contains("MemoryFacts") || stored.Contains("IsReadOnly"));
        }
    }

    [Fact]
    public async Task NullSectionsInTheBody_BecomeDefaults()
    {
        var manager = await _app.AddUserAsync(await _app.AddTenantAsync(), Roles.Manager);
        const string body = """
            {"name":"Nulls","labels":[null],"demographics":null,"socioEconomic":{"profession":null},"bigFive":null,
             "valuesAndInterests":{"interests":null,"dislikes":null},"customFactors":[null,{"label":null}]}
            """;

        var result = await _app.PostAsync(manager, "/api/personas",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        ApiAssert.Ok(result);
        Assert.Equal(30, result.Json.GetProperty("demographics").Number("age"));
        Assert.Empty(result.Json.Texts("labels"));
    }

    /// <summary>The flag decides what the UI offers; it must agree with what the server then allows.</summary>
    [Fact]
    public async Task IsReadOnly_MatchesWhatTheCallerCanDo()
    {
        var package = await _app.AddPackageAsync();
        var tenant = await _app.AddTenantAsync([package]);
        var (manager, user) = (await _app.AddUserAsync(tenant, Roles.Manager), await _app.AddUserAsync(tenant));
        var global = await _app.AddGlobalPersonaAsync(package);
        var own = await _app.AddPersonaAsync(manager);

        foreach (var (caller, persona, readOnly) in new[]
                 {
                     (_app.God, global, false),
                     (_app.God.In(tenant), global, true),
                     (manager, global, true),
                     (user, global, true),
                     (_app.God.In(tenant), own, false),
                     (manager, own, false),
                     (user, own, true)
                 })
        {
            var shown = await _app.ReadAsync(caller, $"/api/personas/{persona}");
            Assert.Equal(readOnly, shown.Flag("isReadOnly"));

            var labels = persona == global ? new[] { package } : [];
            var update = await _app.PostAsync(caller, "/api/personas", new { id = persona, name = "Changed", labels });
            if (readOnly)
            {
                var code = caller == user ? "forbidden" : "persona_read_only"; // users lack personas:write altogether
                ApiAssert.Error(update, HttpStatusCode.Forbidden, code);
                ApiAssert.Error(await _app.DeleteAsync(caller, $"/api/personas/{persona}"), HttpStatusCode.Forbidden, code);
            }
            else
            {
                ApiAssert.Ok(update);
            }
        }

        ApiAssert.Error(await _app.PostAsync(user, "/api/personas", new { name = "New" }),
            HttpStatusCode.Forbidden, "forbidden");
        foreach (var (caller, persona) in new[] { (manager, own), (_app.God, global) })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _app.DeleteAsync(caller, $"/api/personas/{persona}")).Status);
            ApiAssert.Error(await _app.PostAsync(caller, "/api/personas", new { id = persona, name = "Back" }),
                HttpStatusCode.NotFound, "persona_not_found");
            Assert.Null(await TenancyFixture.StoredAsync(_app.Database.Personas, persona));
        }
    }

    [Fact]
    public async Task PersonaDeletedWhileItIsBeingSaved_StaysDeleted()
    {
        var tenant = await _app.AddTenantAsync();
        var id = await _app.AddPersonaAsync(await _app.AddUserAsync(tenant, Roles.Manager));
        var input = new PersonaInput
        {
            Id = id,
            Name = "Late save",
            // Read after the persona was loaded and before it is written back
            CustomFactors = new HookedList(() => _app.Database.Personas.DeleteOne(new BsonDocument("_id", id)))
        };

        var result = await Repository.SaveAsync(ManagerScope(tenant), input, default);

        Assert.Equal(PersonaWriteStatus.NotFound, result.Status);
        Assert.Null(await TenancyFixture.StoredAsync(_app.Database.Personas, id));
    }

    private sealed class HookedList(Action onRead) : List<CustomFactor?>, IEnumerable
    {
        IEnumerator IEnumerable.GetEnumerator()
        {
            onRead();
            return base.GetEnumerator();
        }
    }

    // ================= CLONES AND LIMITS =================

    [Fact]
    public async Task Clone_IsIndependent_AndCarriesNoLabelsOrMemories()
    {
        var package = await _app.AddPackageAsync();
        var tenant = await _app.AddTenantAsync([package]);
        var manager = await _app.AddUserAsync(tenant, Roles.Manager);
        var source = await _app.AddGlobalPersonaAsync(package);
        await _app.Host.Get<PersonaMemoryRepository>().AddAsync(
            ManagerScope(tenant), source, new PersonaMemoryFact { Fact = "Known to the original" });

        var clone = (await Repository.CloneAsync(ManagerScope(tenant), source, default)).Persona!;

        Assert.NotEqual(source, clone.Id);
        Assert.Equal(("tenant", tenant, source), (clone.Scope, clone.TenantId, clone.SourceTemplatePersonaId));
        Assert.Empty(clone.Labels);
        Assert.Empty(clone.MemoryFacts);
        Assert.False(clone.IsReadOnly);

        ApiAssert.Ok(await _app.PostAsync(manager, "/api/personas", new { id = clone.Id, name = "Mine" }));
        Assert.Equal("Global", (await _app.ReadAsync(manager, $"/api/personas/{source}")).Text("name"));

        await _app.ClosePackagesAsync(tenant); // the copy belongs to the tenant
        Assert.Equal("Mine", (await _app.ReadAsync(manager, $"/api/personas/{clone.Id}")).Text("name"));
    }

    [Fact]
    public async Task ParallelCreatesAndClones_NeverExceedTheLimit()
    {
        var package = await _app.AddPackageAsync();
        var source = await _app.AddGlobalPersonaAsync(package);
        var tenant = await _app.AddTenantAsync([package], maxCustomPersonas: 3);
        var scope = ManagerScope(tenant);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async i =>
        {
            while (true)
            {
                try
                {
                    return await (i % 2 == 0
                        ? Repository.SaveAsync(scope, new PersonaInput { Name = "New" }, default)
                        : Repository.CloneAsync(scope, source, default));
                }
                catch (TenantBusyException)
                {
                    // On a slow connection the last ones in the queue get 409 tenant_busy and have to try again
                }
            }
        })).WaitAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(3, results.Count(r => r.Status == PersonaWriteStatus.Ok));
        Assert.Equal(7, results.Count(r => r.Status == PersonaWriteStatus.LimitReached));
        Assert.Equal(3, await _app.Database.Personas.CountDocumentsAsync(new BsonDocument("TenantId", tenant)));

        // God is bound by the tenant's limit too; 0 means unlimited
        var asGod = _app.God.In(tenant);
        ApiAssert.Error(await _app.PostAsync(asGod, "/api/personas", new { name = "Fourth" }),
            HttpStatusCode.Conflict, "persona_limit_reached");
        await _app.SetTenantAsync(tenant, Builders<Tenant>.Update.Set(x => x.MaxCustomPersonas, 0));
        await _app.AddPersonaAsync(asGod, "Fourth");
    }
}
