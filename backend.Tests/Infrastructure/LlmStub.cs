using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Personalities.Api.Tests.Infrastructure;

public sealed record LlmCall(string System, string User)
{
    public string Text => $"{System}\n{User}";

    /// <summary>Summarizing a chat is the only call without a persona.</summary>
    public bool IsCompaction => System.Length == 0;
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

    public string BaseUrl { get; }
    public IReadOnlyList<LlmCall> Calls => _calls.ToArray();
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
            object answer = new { models = Array.Empty<object>() }; // GET /api/tags
            if (context.Request.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(context.Request.InputStream);
                var messages = body.RootElement.GetProperty("messages").EnumerateArray()
                    .ToLookup(m => m.GetProperty("role").GetString(), m => m.GetProperty("content").GetString());
                var call = new LlmCall(string.Join("\n", messages["system"]), string.Join("\n", messages["user"]));
                _calls.Enqueue(call);
                answer = new
                {
                    message = new { role = "assistant", content = await Reply(call) },
                    prompt_eval_count = PromptTokens,
                    eval_count = CompletionTokens
                };
            }

            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(answer));
            context.Response.Close();
        }
        catch (Exception)
        {
            context.Response.Abort(); // the application reports an LLM error
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Close();
        await _loop;
    }
}
