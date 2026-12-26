using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>Cloning, and permissions that god gave or took one by one. PersonaIsolationTests covers the roles.</summary>
[Collection(EndpointsCollection.Name)]
public class PersonaAccessTests(TenancyFixture app)
{
    [Fact]
    public async Task CloningAnInvisiblePersona_LooksLikeCloningAMissingOne()
    {
        var (own, other) = (await app.AddTenantAsync(), await app.AddTenantAsync());
        var manager = await app.AddUserAsync(own, Roles.Manager);
        var hidden = new[]
        {
            await app.AddPersonaAsync(app.God.In(other), "Foreign"),
            await app.AddGlobalPersonaAsync(await app.AddPackageAsync()),
            await app.AddGlobalPersonaAsync()
        };

        foreach (var caller in new[] { manager, manager.In(other), app.God.In(own) })
        {
            var missing = await app.PostAsync(caller, "/api/personas/no-such-persona/clone");
            ApiAssert.Error(missing, HttpStatusCode.NotFound, "persona_not_found");
            foreach (var persona in hidden)
            {
                var result = await app.PostAsync(caller, $"/api/personas/{persona}/clone");
                Assert.Equal((missing.Status, missing.Body), (result.Status, result.Body));
            }
        }

        Assert.Equal(0, await app.Database.Personas.CountDocumentsAsync(new BsonDocument("TenantId", own)));
    }

    [Fact]
    public async Task ExtraPermissions_WorkInsideTheTenantOnly()
    {
        var package = await app.AddPackageAsync();
        var tenant = await app.AddTenantAsync([package]);
        var global = await app.AddGlobalPersonaAsync(package);
        var writer = await app.AddUserAsync(tenant, extra: ["personas:write"]);
        var cloner = await app.AddUserAsync(tenant, extra: ["personas:clone"]);

        var written = await app.PostAsync(writer, "/api/personas", new { name = "Written" });
        ApiAssert.Ok(written);
        Assert.Equal(("tenant", false), (written.Json.Text("scope"), written.Json.Flag("isReadOnly")));
        ApiAssert.Error(await app.PostAsync(writer, "/api/personas", new { id = global, name = "Changed" }),
            HttpStatusCode.Forbidden, "persona_read_only");
        ApiAssert.Error(await app.PostAsync(writer, $"/api/personas/{global}/clone"), HttpStatusCode.Forbidden, "forbidden");

        // Cloning does not include changing the copy afterwards, and the copy says so
        var clone = await app.PostAsync(cloner, $"/api/personas/{global}/clone");
        ApiAssert.Ok(clone);
        Assert.Equal(("tenant", true, global),
            (clone.Json.Text("scope"), clone.Json.Flag("isReadOnly"), clone.Json.Text("sourceTemplatePersonaId")));
        ApiAssert.Error(await app.PostAsync(cloner, "/api/personas", new { id = clone.Json.Text("id"), name = "Changed" }),
            HttpStatusCode.Forbidden, "forbidden");
    }

    /// <summary>How a persona is compiled is the platform's know-how; tenants only get the factors.</summary>
    [Fact]
    public async Task CompiledParts_AreSentToGodOnly()
    {
        var package = await app.AddPackageAsync();
        var tenant = await app.AddTenantAsync([package]);
        var global = await app.AddGlobalPersonaAsync(package);
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var user = await app.AddUserAsync(tenant);

        async Task<List<string>> AnswersAsync(Caller caller, bool canWrite)
        {
            var results = new List<ApiResult>
            {
                await app.GetAsync(caller, "/api/personas"),
                await app.GetAsync(caller, $"/api/personas/{global}")
            };
            if (canWrite)
            {
                var created = await app.PostAsync(caller, "/api/personas", new { name = "Own" });
                results.Add(created);
                results.Add(await app.PostAsync(caller, "/api/personas", new { id = created.Json.Text("id"), name = "Again" }));
                results.Add(await app.PostAsync(caller, $"/api/personas/{global}/clone"));
            }

            results.ForEach(ApiAssert.Ok);
            return results.Select(r => r.Body).ToList();
        }

        var toTenant = (await AnswersAsync(manager, canWrite: true)).Concat(await AnswersAsync(user, canWrite: false));
        Assert.All(toTenant, body =>
        {
            Assert.Contains("\"bigFive\"", body);
            Assert.DoesNotContain("compiledSystemPromptMd", body);
            Assert.DoesNotContain("synthesizedProfile", body);
        });
        Assert.All(await AnswersAsync(app.God.In(tenant), canWrite: true), body =>
        {
            Assert.Contains("\"compiledSystemPromptMd\":\"#", body);
            Assert.Contains("\"synthesizedProfile\":{", body);
        });

        // Only the answer is reduced: what a manager saved still has its prompt
        var own = (await app.ReadAsync(manager, "/api/personas")).EnumerateArray().First(p => p.Text("name") == "Again").Text("id");
        var stored = (await TenancyFixture.StoredAsync(app.Database.Personas, own))!;
        Assert.NotEmpty(stored["CompiledSystemPromptMd"].AsString);
        Assert.NotEmpty(stored["SynthesizedProfile"]["DevelopmentalSummary"].AsString);
    }

    /// <summary>The second line of defence, should a route ever lose its policy.</summary>
    [Fact]
    public async Task Repository_RefusesWritesWithoutThePermission()
    {
        var tenant = await app.AddTenantAsync();
        var persona = await app.AddPersonaAsync(app.God.In(tenant));
        var personas = app.Host.Get<PersonaRepository>();
        var reader = new TenantScope(tenant, "reader", IsPlatformView: false, CanWritePersonas: false);
        var before = await TenancyFixture.StoredAsync(app.Database.Personas, persona);

        Assert.Equal(PersonaWriteStatus.ReadOnly, (await personas.SaveAsync(reader, new PersonaInput { Name = "New" }, default)).Status);
        Assert.Equal(PersonaWriteStatus.ReadOnly,
            (await personas.SaveAsync(reader, new PersonaInput { Id = persona, Name = "Changed" }, default)).Status);
        Assert.Equal(PersonaWriteStatus.ReadOnly, (await personas.DeleteAsync(reader, persona, default)).Status);

        Assert.Equal(before, await TenancyFixture.StoredAsync(app.Database.Personas, persona));
        Assert.Equal(1, await app.Database.Personas.CountDocumentsAsync(new BsonDocument("TenantId", tenant)));
    }
}
