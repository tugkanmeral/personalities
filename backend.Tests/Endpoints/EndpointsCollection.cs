using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>
/// Endpoint tests run beside the isolation tests, on a database of their own. Like there: every test creates its own
/// tenants, users and packages, and never counts what god sees.
/// </summary>
[CollectionDefinition(Name)]
public sealed class EndpointsCollection : ICollectionFixture<TenancyFixture>
{
    public const string Name = "Endpoints";
}

/// <summary>Tests that watch what reaches the LLM.</summary>
[CollectionDefinition(Name)]
public sealed class LlmEndpointsCollection : ICollectionFixture<TenancyFixture>
{
    public const string Name = "LlmEndpoints";
}
