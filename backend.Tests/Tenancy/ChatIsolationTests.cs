using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Tenancy;

/// <summary>A chat belongs to one user in one tenant: reading, writing, prompts and races.</summary>
[Collection(TenancyFixture.Name)]
public class ChatIsolationTests
{
    private readonly TenancyFixture _app;

    public ChatIsolationTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private Task<BsonDocument?> StoredAsync(string id) => TenancyFixture.StoredAsync(_app.Database.Chats, id);

    /// <summary>Only god may ask for a summary; for everybody else the server decides when to make one.</summary>
    private Task<ApiResult> CompactAsync(Caller god, string id) => _app.PostAsync(god, $"/api/chat/sessions/{id}/compact");

    private static string[] MessageTexts(ApiResult session)
    {
        ApiAssert.Ok(session);
        return session.Json.Items("messages").Select(m => m.Text("content")).ToArray();
    }

    // ================= ACCESS =================

    [Fact]
    public async Task ForeignChat_IsIndistinguishableFromAMissingOne()
    {
        var package = await _app.AddPackageAsync();
        var persona = await _app.AddGlobalPersonaAsync(package);
        var (a, b) = (await _app.AddTenantAsync([package]), await _app.AddTenantAsync([package]));
        var owner = await _app.AddUserAsync(a);
        var chat = await _app.StartChatAsync(owner, [persona]);
        ApiAssert.Ok(await _app.SayAsync(owner, chat, "Private"));

        // God is the same user in every tenant, so the tenant has to separate these two
        var gods = await _app.StartChatAsync(_app.God.In(a), [persona]);

        var callsBefore = _app.Llm.Calls.Count;
        var missing = Guid.NewGuid().ToString("N");
        foreach (var (caller, foreign) in new[]
                 {
                     (await _app.AddUserAsync(a), chat),
                     (await _app.AddUserAsync(a, Roles.Manager), chat),
                     (await _app.AddUserAsync(b, Roles.Manager), chat),
                     ((await _app.AddUserAsync(b)).In(a), chat), // the header is only for god
                     (_app.God.In(a), chat),
                     (_app.God, chat),
                     (_app.God.In(b), gods),
                     (_app.God, gods)
                 })
        {
            var stored = await StoredAsync(foreign);
            var requests = new List<Func<string, Task<ApiResult>>>
            {
                id => _app.GetAsync(caller, $"/api/chat/sessions/{id}"),
                id => _app.GetAsync(caller, $"/api/chat/sessions/{id}/messages"),
                id => _app.SayAsync(caller, id, "Hello"),
                id => _app.DeleteAsync(caller, $"/api/chat/sessions/{id}")
            };
            if (caller.UserId == _app.God.UserId)
            {
                requests.Add(id => CompactAsync(caller, id));
            }

            foreach (var request in requests)
            {
                var result = await request(foreign);
                ApiAssert.Error(result, HttpStatusCode.NotFound, "session_not_found");
                Assert.Equal((await request(missing)).Body, result.Body);
            }

            Assert.DoesNotContain(foreign, await _app.ListIdsAsync(caller, "/api/chat/sessions"));
            Assert.DoesNotContain(foreign, await _app.ListIdsAsync(caller, $"/api/chat/sessions?personaId={persona}"));
            Assert.Equal(stored, await StoredAsync(foreign));
        }

        Assert.Equal(callsBefore, _app.Llm.Calls.Count);
        Assert.Null(await StoredAsync(missing));
        Assert.Equal([chat], await _app.ListIdsAsync(owner, "/api/chat/sessions"));
    }

    // ================= PROMPTS =================

    [Fact]
    public async Task Prompt_ContainsNothingOfOtherUsersOrTenants()
    {
        var package = await _app.AddPackageAsync();
        var persona = await _app.AddGlobalPersonaAsync(package);
        var a = await _app.AddTenantAsync([package]);
        var owner = await _app.AddUserAsync(a);

        // A chat with everything that can end up in a prompt: title, messages, summary and a remembered fact
        _app.Llm.Reply = call => Task.FromResult(call.IsCompaction
            ? LlmStub.Summary("SUMMARY-MARK")
            : LlmStub.Say("REPLY-MARK", fact: "The user keeps FACT-MARK.", confidential: true));
        var chat = await _app.StartChatAsync(owner, [persona], "TITLE-MARK");
        for (var i = 0; i < 7; i++) // enough for the server to summarize on its own
        {
            ApiAssert.Ok(await _app.SayAsync(owner, chat, "MESSAGE-MARK"));
        }

        Assert.Equal("SUMMARY-MARK", (await StoredAsync(chat))!["RollingSummary"]);
        _app.Llm.Reset();

        async Task<string> PromptAsync(Caller caller) =>
            (await _app.PromptOfAsync(caller, await _app.StartChatAsync(caller, [persona]))).Text;

        string[] ofTheChat = ["TITLE-MARK", "MESSAGE-MARK", "REPLY-MARK", "SUMMARY-MARK"];

        // The owner's own next chat proves that the marks do reach a prompt
        var ownPrompt = await PromptAsync(owner);
        Assert.All([.. ofTheChat, "FACT-MARK"], mark => Assert.Contains(mark, ownPrompt));

        foreach (var colleague in new[] { await _app.AddUserAsync(a), _app.God.In(a) })
        {
            var prompt = await PromptAsync(colleague);
            Assert.All(ofTheChat, mark => Assert.DoesNotContain(mark, prompt));
            Assert.Contains("FACT-MARK", prompt); // memories are shared inside the tenant
        }

        // God is the same user everywhere, but what they said in one tenant stays there
        ApiAssert.Ok(await _app.SayAsync(
            _app.God.In(a), await _app.StartChatAsync(_app.God.In(a), [persona]), "GOD-MARK"));
        Assert.Contains("GOD-MARK", await PromptAsync(_app.God.In(a)));

        var b = await _app.AddTenantAsync([package]);
        foreach (var outsider in new[] { await _app.AddUserAsync(b), _app.God.In(b), _app.God })
        {
            Assert.DoesNotContain("-MARK", await PromptAsync(outsider));
        }

        // The Arena does not use memories at all
        var before = _app.Llm.Calls.Count;
        ApiAssert.Ok(await _app.PostAsync(owner, "/api/arena/ask", new { personaIds = new[] { persona }, question = "?" }));
        Assert.DoesNotContain("-MARK", Assert.Single(_app.Llm.Calls.Skip(before)).Text);
    }

    // ================= PERSONAS THAT ARE NO LONGER AVAILABLE =================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChatWithAnUnavailablePersona_CanOnlyBeReadAndDeleted(bool packageClosed)
    {
        var package = await _app.AddPackageAsync();
        var tenant = await _app.AddTenantAsync([package]);
        var manager = await _app.AddUserAsync(tenant, Roles.Manager);
        var (global, own) = (await _app.AddGlobalPersonaAsync(package), await _app.AddPersonaAsync(manager));
        var chat = await _app.StartChatAsync(manager, [global, own]);
        ApiAssert.Ok(await _app.SayAsync(manager, chat, "Hello both"));
        var gods = await _app.StartChatAsync(_app.God.In(tenant), [global, own]);

        await (packageClosed
            ? _app.ClosePackagesAsync(tenant)
            : _app.DeleteAsync(manager, $"/api/personas/{own}"));
        var available = packageClosed ? own : global;
        _app.Llm.Reset();

        foreach (var result in new[]
                 {
                     await _app.SayAsync(manager, chat, "Anyone?"),
                     await _app.SayAsync(manager, chat, "Only you", targetPersonaIds: [available]),
                     await CompactAsync(_app.God.In(tenant), gods)
                 })
        {
            ApiAssert.Error(result, HttpStatusCode.Conflict, "persona_unavailable");
        }

        Assert.Empty(_app.Llm.Calls);
        Assert.Equal(["Hello both", "Fine.", "Fine."],
            MessageTexts(await _app.GetAsync(manager, $"/api/chat/sessions/{chat}")));
        Assert.Equal(3, MessageTexts(await _app.GetAsync(manager, $"/api/chat/sessions/{chat}/messages")).Length);
        Assert.Equal(HttpStatusCode.NoContent,
            (await _app.DeleteAsync(manager, $"/api/chat/sessions/{chat}")).Status);
    }

    // ================= RACES =================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChatDeletedDuringALlmCall_StaysDeleted(bool compacting)
    {
        var (user, chat) = await StartOwnChatAsync(messages: 2, asGod: compacting);
        var gate = _app.Llm.HoldReplies();

        var running = compacting
            ? CompactAsync(user, chat)
            : _app.SayAsync(user, chat, "Too late");
        await gate.Arrived;
        Assert.Equal(HttpStatusCode.NoContent, (await _app.DeleteAsync(user, $"/api/chat/sessions/{chat}")).Status);
        gate.Release();

        ApiAssert.Error(await running, HttpStatusCode.NotFound, "session_not_found");
        Assert.Null(await StoredAsync(chat));
    }

    [Fact]
    public async Task ParallelSends_StoreExactlyTheWinnersMessages()
    {
        var (user, chat) = await StartOwnChatAsync(messages: 0);
        var gate = _app.Llm.HoldReplies(expectedCalls: 2);

        string[] texts = ["First", "Second"];
        var sends = texts.Select(text => _app.SayAsync(user, chat, text)).ToArray();
        await gate.Arrived; // both have loaded the same version of the chat
        gate.Release();
        var results = await Task.WhenAll(sends);

        var winner = Assert.Single(texts.Index(), x => results[x.Index].Status == HttpStatusCode.OK);
        ApiAssert.Error(results[1 - winner.Index], HttpStatusCode.Conflict, "session_conflict");
        Assert.Equal([winner.Item, "Fine."], MessageTexts(await _app.GetAsync(user, $"/api/chat/sessions/{chat}")));
    }

    [Fact]
    public async Task CompactDuringASend_IsNotOverwritten()
    {
        var (god, chat) = await StartOwnChatAsync(messages: 2, asGod: true);
        var gate = _app.Llm.HoldReplies(when: call => !call.IsCompaction);

        var send = _app.SayAsync(god, chat, "Outdated");
        await gate.Arrived;
        ApiAssert.Ok(await CompactAsync(god, chat));
        gate.Release();

        ApiAssert.Error(await send, HttpStatusCode.Conflict, "session_conflict");
        var stored = await StoredAsync(chat);
        Assert.Equal("A summary.", stored!["RollingSummary"]);
        Assert.DoesNotContain("Outdated", stored.ToString());
    }

    [Fact]
    public async Task ClosedBrowserTab_DoesNotLoseThePaidReply()
    {
        var (user, chat) = await StartOwnChatAsync(messages: 0);
        var gate = _app.Llm.HoldReplies();
        using var http = _app.Host.CreateClient();
        using var tab = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/chat/sessions/{chat}/messages");
        request.Headers.Authorization = new("Bearer", user.Token);
        request.Content = System.Net.Http.Json.JsonContent.Create(new { content = "Still there?" });

        var send = http.SendAsync(request, tab.Token);
        await gate.Arrived;
        await tab.CancelAsync();
        gate.Release();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);

        var stored = 0;
        for (var i = 0; i < 100 && stored == 0; i++)
        {
            await Task.Delay(100);
            stored = (await StoredAsync(chat))!["Messages"].AsBsonArray.Count;
        }

        Assert.Equal(2, stored);
    }

    private async Task<(Caller User, string Chat)> StartOwnChatAsync(int messages, bool asGod = false)
    {
        var tenant = await _app.AddTenantAsync();
        var user = asGod ? _app.God.In(tenant) : await _app.AddUserAsync(tenant, Roles.Manager);
        var chat = await _app.StartChatAsync(user, [await _app.AddPersonaAsync(user)]);
        for (var i = 0; i < messages; i++)
        {
            ApiAssert.Ok(await _app.SayAsync(user, chat, $"Message {i}"));
        }

        return (user, chat);
    }

    // ================= PAGING =================

    [Fact]
    public async Task Cursor_IsNeverEvaluatedAsAnExpression()
    {
        var (user, chat) = await StartOwnChatAsync(messages: 2);
        var path = $"/api/chat/sessions/{chat}/messages?beforeMessageId=";

        var all = await _app.ReadAsync(user, $"/api/chat/sessions/{chat}/messages");
        var third = all.Items("messages")[2].Text("id");
        Assert.Equal(["Message 0", "Fine."], MessageTexts(await _app.GetAsync(user, path + third)));

        var unknown = (await _app.GetAsync(user, path + "unknown")).Body;
        Assert.Equal(all.ToString(), unknown);
        foreach (var expression in new[] { "$Title", "$Messages.0.Id", "$$ROOT", "$" })
        {
            Assert.Equal(unknown, (await _app.GetAsync(user, path + Uri.EscapeDataString(expression))).Body);
        }

        // An expression that yields a real message id would be a working oracle for stored data
        await _app.Database.Chats.UpdateOneAsync(
            new BsonDocument("_id", chat), Builders<BsonDocument>.Update.Set("Title", third));
        Assert.Equal(unknown, (await _app.GetAsync(user, path + "%24Title")).Body);
    }
}
