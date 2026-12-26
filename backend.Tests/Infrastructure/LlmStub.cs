using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>What reached the LLM. ApiKey is null for Ollama, which has none.</summary>
public sealed record LlmCall(string System, string User, string Provider, string Model, string? ApiKey)
{
    public string Text => $"{System}\n{User}";

    /// <summary>Summarizing a chat is the only call without a persona.</summary>
    public bool IsCompaction => System.Length == 0;
}

/// <summary>Throw it from LlmStub.Reply to answer with an error of the provider.</summary>
public sealed class LlmFailure(int status, string body) : Exception
{
    public int Status => status;
    public string Body => body;
}

/// <summary>
/// A local server that speaks the Ollama chat API. It records every prompt the application sends; Reply decides the
/// answer and may block, which makes races between a running turn and other requests deterministic.
/// </summary>
public sealed class LlmStub : IAsyncDisposable
{
    public const int PromptTokens = 10;
    public const int CompletionTokens = 5;

    private readonly HttpListener _listener = new();
    private readonly Task _loop;
    private readonly ConcurrentQueue<LlmCall> _calls = new();
    private int _modelListRequests;

    public string BaseUrl { get; }
    public IReadOnlyList<LlmCall> Calls => _calls.ToArray();

    /// <summary>How often the application asked for the installed models.</summary>
    public int ModelListRequests => Volatile.Read(ref _modelListRequests);

    public Func<LlmCall, Task<string>> Reply { get; set; } = DefaultReply;

    public LlmStub()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        BaseUrl = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();
        _listener.Prefixes.Add(BaseUrl + "/");
        _listener.Start();
        _loop = AcceptAsync();
    }

    public static string Say(string reply, string? fact = null, bool confidential = false) =>
        JsonSerializer.Serialize(new { reply, newMemoryFact = fact ?? "", isConfidential = confidential });

    public static string Summary(string text) => JsonSerializer.Serialize(new { updatedSummary = text });

    private static Task<string> DefaultReply(LlmCall call) =>
        Task.FromResult(call.IsCompaction ? Summary("A summary.") : Say("Fine."));

    /// <summary>Forgets recorded calls and restores the default reply.</summary>
    public void Reset()
    {
        _calls.Clear();
        Reply = DefaultReply;
    }

    /// <summary>Holds back the matching replies: await Arrived, change something, then call Release.</summary>
    public Gate HoldReplies(int expectedCalls = 1, Func<LlmCall, bool>? when = null)
    {
        var gate = new Gate(expectedCalls);
        Reply = async call =>
        {
            if (when?.Invoke(call) != false)
            {
                await gate.PassAsync();
            }

            return await DefaultReply(call);
        };
        return gate;
    }

    public sealed class Gate(int expectedCalls)
    {
        private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public Task Arrived => _arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        public void Release() => _released.TrySetResult();

        internal Task PassAsync()
        {
            if (Interlocked.Increment(ref _calls) == expectedCalls)
            {
                _arrived.TrySetResult();
            }

            return _released.Task;
        }
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (!_listener.IsListening)
            {
                return;
            }

            _ = AnswerAsync(context);
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        try
        {
            object answer;
            if (context.Request.HttpMethod == "GET")
            {
                Interlocked.Increment(ref _modelListRequests);
                answer = new { models = new[] { new { name = "stub-model" } } }; // /api/tags
            }
            else
            {
                using var body = await JsonDocument.ParseAsync(context.Request.InputStream);
                var messages = body.RootElement.GetProperty("messages").EnumerateArray()
                    .ToLookup(m => m.GetProperty("role").GetString(), m => m.GetProperty("content").GetString());
                var call = new LlmCall(string.Join("\n", messages["system"]), string.Join("\n", messages["user"]),
                    "Ollama", body.RootElement.GetProperty("model").GetString()!, ApiKey: null);
                answer = new
                {
                    message = new { role = "assistant", content = await RecordAsync(call) },
                    prompt_eval_count = PromptTokens,
                    eval_count = CompletionTokens
                };
            }

            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(answer));
            context.Response.Close();
        }
        catch (LlmFailure failure)
        {
            context.Response.StatusCode = failure.Status;
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(failure.Body));
            context.Response.Close();
        }
        catch (Exception)
        {
            context.Response.Abort(); // the application reports an LLM error
        }
    }

    private Task<string> RecordAsync(LlmCall call)
    {
        _calls.Enqueue(call);
        return Reply(call);
    }

    /// <summary>
    /// Answers every request to another machine in place of Gemini, so a test can offer provider "Gemini" without
    /// ever calling it. Requests to this machine pass.
    /// </summary>
    public DelegatingHandler InterceptGemini() => new GeminiInterceptor(this);

    private sealed class GeminiInterceptor(LlmStub stub) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            if (url.IsLoopback)
            {
                return await base.SendAsync(request, ct);
            }

            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var system = body.RootElement.TryGetProperty("systemInstruction", out var instruction) ? TextOf(instruction) : "";
            var model = Uri.UnescapeDataString(url.Segments[^1]).Split(':')[0];
            var key = System.Web.HttpUtility.ParseQueryString(url.Query)["key"];
            var call = new LlmCall(system, TextOf(body.RootElement.GetProperty("contents")[0]), "Gemini", model, key);
            try
            {
                var text = await stub.RecordAsync(call);
                return Json(200, JsonSerializer.Serialize(
                    new { candidates = new[] { new { content = new { parts = new[] { new { text } } } } } }));
            }
            catch (LlmFailure failure)
            {
                return Json(failure.Status, failure.Body);
            }
        }

        private static string TextOf(JsonElement content) => content.GetProperty("parts")[0].GetProperty("text").GetString()!;

        private static HttpResponseMessage Json(int status, string body) => new((HttpStatusCode)status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Close();
        await _loop;
    }
}
