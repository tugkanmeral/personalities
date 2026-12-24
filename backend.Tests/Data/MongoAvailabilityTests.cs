using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Data;

/// <summary>Behaviour while MongoDB is down, and recovery afterwards.</summary>
[Collection(ApiFixture.Name)]
public class MongoAvailabilityTests(ApiFixture api)
{
    [Fact]
    public async Task UnreachableMongo_Gives503_WithoutDetails_AndTheHostKeepsRunning()
    {
        await using var factory = api.CreateFactory(new Dictionary<string, string?>
        {
            ["MongoDbSettings:ConnectionString"] = ApiFactory.UnreachableMongo
        });
        var client = factory.CreateApiClient();
        ApiAssert.Ok(await client.GetAsync("/api/health"));

        // A well-formed token, so the failure happens while validating the session
        var user = ApiFixture.NewUser("some-tenant");
        var token = new TokenForge(api.Secrets, user).Sign();
        var refresh = await client.RefreshAsync("some-refresh-token");

        foreach (var result in new[]
                 {
                     await client.LoginAsync(api.Secrets.GodEmail, api.Secrets.GodPassword),
                     await client.MeAsync(token),
                     refresh,
                     await client.LogoutAsync("some-refresh-token")
                 })
        {
            ApiAssert.Error(result, HttpStatusCode.ServiceUnavailable, "database_unavailable");
            foreach (var detail in new[] { "127.0.0.1", "Exception", "Mongo", "   at " })
            {
                Assert.DoesNotContain(detail, result.Body);
            }
        }

        Assert.Null(refresh.RefreshSetCookie); // an outage must not sign the user out
        ApiAssert.Ok(await client.GetAsync("/api/health"));
    }

    [Fact]
    public async Task OutageAfterASuccessfulStart_IsAlso503()
    {
        var token = (await api.LoginGodAsync()).AccessToken;
        ApiAssert.Error(await api.Client.GetAsync(ProbeEndpoints.DriverTimeout, token),
            HttpStatusCode.ServiceUnavailable, "database_unavailable");
    }

    [Fact]
    public async Task PrimaryElection_IsAlso503()
    {
        // TestServer rethrows unhandled exceptions, which would be a 500 in production
        var token = (await api.LoginGodAsync()).AccessToken;
        ApiAssert.Error(await api.Client.GetAsync(ProbeEndpoints.NotPrimary, token),
            HttpStatusCode.ServiceUnavailable, "database_unavailable");
    }

    [Theory]
    [InlineData("{0}@localhost")] // no scheme
    [InlineData("mongodb://{0}@")] // no host
    [InlineData("mongodb://{0}@extra@localhost")] // unescaped password
    [InlineData("mongodb://{0}@localhost/?maxPoolSize=many")]
    public async Task BrokenConnectionString_IsNotLogged(string format)
    {
        var secret = Guid.NewGuid().ToString("N");
        var connectionString = string.Format(format, $"user:{secret}");
        Assert.Throws<MongoConfigurationException>(() => MongoUrl.Create(connectionString));

        await using var factory = api.CreateFactory(new Dictionary<string, string?>
        {
            ["MongoDbSettings:ConnectionString"] = connectionString
        });
        var client = factory.CreateApiClient();

        var login = await client.LoginAsync(api.Secrets.GodEmail, api.Secrets.GodPassword);

        ApiAssert.Error(login, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        Assert.Contains("MongoDB is unavailable", factory.Logs.AllText);
        Assert.DoesNotContain(secret, factory.Logs.AllText);
    }

    [Fact]
    public async Task Application_Recovers_AfterAFailedStart()
    {
        var time = new OffsetTimeProvider();
        var outage = new SwitchableInitializer { Failing = true };
        await using var factory = api.CreateFactory(configureServices: services =>
        {
            services.AddSingleton<IMongoInitializer>(outage);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(time);
        });
        var client = factory.CreateApiClient();

        async Task<ApiResult> LoginAsync() => await client.LoginAsync(api.Secrets.GodEmail, api.Secrets.GodPassword);

        ApiAssert.Error(await LoginAsync(), HttpStatusCode.ServiceUnavailable, "database_unavailable");
        ApiAssert.Ok(await client.GetAsync("/api/health"));

        outage.Failing = false;
        time.Advance(TimeSpan.FromSeconds(4));
        ApiAssert.Ok(await LoginAsync());
    }

    // ================= MONGO CONTEXT =================

    private MongoContext Context(TimeProvider time, params IMongoInitializer[] initializers) => new(
        Options.Create(api.Database.Settings), initializers, time, NullLogger<MongoContext>.Instance);

    [Fact]
    public async Task FailedAttempt_FailsFastFor3Seconds_ThenRetries()
    {
        var time = new OffsetTimeProvider();
        var initializer = new SwitchableInitializer { Failing = true };
        var context = Context(time, initializer);

        await Assert.ThrowsAsync<MongoUnavailableException>(() => context.GetDatabaseAsync());
        Assert.Equal(1, initializer.Calls);
        Assert.False(context.IsReady);

        initializer.Failing = false;
        await Assert.ThrowsAsync<MongoUnavailableException>(() => context.GetDatabaseAsync());
        Assert.Equal(1, initializer.Calls); // no new attempt yet

        time.Advance(TimeSpan.FromSeconds(3.1));
        var db = await context.GetDatabaseAsync();
        Assert.Equal(api.Database.Settings.DatabaseName, db.DatabaseNamespace.DatabaseName);
        Assert.True(context.IsReady);
        await context.GetDatabaseAsync();
        Assert.Equal(2, initializer.Calls);
    }

    [Theory]
    [InlineData(1, false, 2, true)] // one lost connection is invisible to the caller
    [InlineData(int.MaxValue, false, 2, false)] // only one retry
    [InlineData(1, true, 1, false)] // wrong credentials do not get better
    public async Task LostConnection_IsRetriedOnce_WithinTheSameAttempt(
        int failures, bool authentication, int expectedCalls, bool ready)
    {
        var connection = new ConnectionId(new ServerId(new ClusterId(1), new DnsEndPoint("localhost", 1)));
        var time = new OffsetTimeProvider();
        var initializer = new SwitchableInitializer
        {
            OnRun = () =>
            {
                if (failures-- > 0)
                {
                    throw authentication
                        ? new MongoAuthenticationException(connection, "Simulated wrong password")
                        : new MongoConnectionException(connection, "Simulated lost connection");
                }
            }
        };
        var context = Context(time, initializer);

        if (ready)
        {
            await context.GetDatabaseAsync();
        }
        else
        {
            await Assert.ThrowsAsync<MongoUnavailableException>(() => context.GetDatabaseAsync());
            await Assert.ThrowsAsync<MongoUnavailableException>(() => context.GetDatabaseAsync()); // fails fast
        }

        Assert.Equal(expectedCalls, initializer.Calls);
        Assert.Equal(ready, context.IsReady);
    }

    [Fact]
    public async Task ParallelFirstCalls_InitializeOnce_InOrder()
    {
        var order = new List<int>();
        var context = Context(TimeProvider.System,
            new SwitchableInitializer { Order = 20, OnRun = () => order.Add(20) },
            new SwitchableInitializer { Order = 10, OnRun = () => order.Add(10) });

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => context.GetDatabaseAsync()));

        Assert.Equal([10, 20], order);
    }

    [Fact]
    public async Task CancelledCaller_DoesNotCountAsAnOutage()
    {
        using var cancellation = new CancellationTokenSource();
        var initializer = new SwitchableInitializer { OnRun = cancellation.Cancel };
        var context = Context(TimeProvider.System, initializer);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.GetDatabaseAsync(cancellation.Token));
        await context.GetDatabaseAsync(); // would throw MongoUnavailableException during the 3 s back-off

        Assert.Equal(2, initializer.Calls);
    }

    private sealed class SwitchableInitializer : IMongoInitializer
    {
        private int _calls;

        public int Order { get; init; } = 99;
        public bool Failing { get; set; }
        public Action? OnRun { get; init; }
        public int Calls => _calls;

        public Task InitializeAsync(IMongoDatabase db, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            OnRun?.Invoke();
            ct.ThrowIfCancellationRequested();
            return Failing ? throw new TimeoutException("Simulated outage") : Task.CompletedTask;
        }
    }
}
