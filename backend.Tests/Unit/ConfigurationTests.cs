using System.Text.Json;
using Microsoft.Extensions.Options;
using Personalities.Api.Configuration;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Unit;

/// <summary>Startup validation. The hosts here point at an unreachable MongoDB and never touch a database.</summary>
public class ConfigurationTests
{
    private readonly TestSecrets _secrets = new();

    private ApiFactory Factory(params (string Key, string? Value)[] overrides)
    {
        var settings = overrides.ToDictionary(o => o.Key, o => o.Value);
        settings["MongoDbSettings:ConnectionString"] = ApiFactory.UnreachableMongo;
        return new ApiFactory("PersonalitiesTest_neverCreated", _secrets, settings);
    }

    private static string StartupError(ApiFactory factory)
    {
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateApiClient());
        Assert.IsType<OptionsValidationException>(error.GetBaseException());
        return error.ToString() + factory.Logs.AllText;
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    [InlineData("kq8ZtP2vXw5mRj7Lb4Ns9Yc3Hd6Gf1a")] // 31 bytes
    [InlineData("YOUR_JWT_SIGNING_KEY_AT_LEAST_32_BYTES")]
    [InlineData("please-change_me-0123456789-0123456789-0123456789")]
    [InlineData("placeholder-0123456789-0123456789-0123456789-0123")]
    public async Task UnusableSigningKey_StopsStartup_WithoutPrintingIt(string key)
    {
        await using var factory = Factory(("JwtSettings:SigningKey", key));

        var error = StartupError(factory);

        Assert.Contains("JwtSettings:SigningKey", error);
        if (!string.IsNullOrWhiteSpace(key))
        {
            Assert.DoesNotContain(key, error);
        }
    }

    [Fact]
    public async Task ShortSigningKey_FailsEvenWhenTheEnvironmentHasAGoodOne()
    {
        await using var factory = Factory(("JwtSettings:SigningKey", "too-short"), ("JWT_SIGNING_KEY", _secrets.SigningKey));
        Assert.Contains("JwtSettings:SigningKey", StartupError(factory));
    }

    [Theory]
    [InlineData("")]
    [InlineData("YOUR_JWT_SIGNING_KEY_AT_LEAST_32_BYTES")]
    public async Task EnvironmentSigningKey_IsUsed_WhenTheSettingIsUnset(string configured)
    {
        await using var factory = Factory(
            ("JwtSettings:SigningKey", configured), ("JWT_SIGNING_KEY", _secrets.SigningKey));
        factory.CreateApiClient();
        Assert.Equal(_secrets.SigningKey, factory.Get<IOptions<JwtSettings>>().Value.SigningKey);
    }

    [Fact]
    public async Task ConfiguredSigningKey_WinsOverTheEnvironment()
    {
        await using var factory = Factory(("JWT_SIGNING_KEY", new TestSecrets().SigningKey));
        factory.CreateApiClient();
        Assert.Equal(_secrets.SigningKey, factory.Get<IOptions<JwtSettings>>().Value.SigningKey);
    }

    [Theory]
    [InlineData("JwtSettings:Issuer", "")]
    [InlineData("JwtSettings:Audience", "")]
    [InlineData("JwtSettings:AccessTokenMinutes", "0")]
    [InlineData("JwtSettings:RefreshTokenDays", "0")]
    [InlineData("JwtSettings:RefreshReuseGraceSeconds", "-1")]
    public async Task OtherInvalidJwtSettings_StopStartup(string key, string value)
    {
        await using var factory = Factory((key, value));
        Assert.Contains(key, StartupError(factory));
    }

    [Fact]
    public void ExampleSettings_Parse_AndShipNoUsableSecret()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "appsettings.Example.json");
        var root = JsonDocument.Parse(File.ReadAllText(path)).RootElement;

        Assert.True(ConfigPlaceholders.IsUnset(root.GetProperty("JwtSettings").GetProperty("SigningKey").GetString()));
        Assert.Equal("", root.GetProperty("BootstrapGodSettings").GetProperty("Email").GetString());
        Assert.Equal("", root.GetProperty("BootstrapGodSettings").GetProperty("Password").GetString());
        Assert.True(ConfigPlaceholders.IsUnset(
            root.GetProperty("LlmSettings").GetProperty("Gemini").GetProperty("ApiKey").GetString()));
        Assert.DoesNotContain("@", root.GetProperty("MongoDbSettings").GetProperty("ConnectionString").GetString());
        Assert.True(root.TryGetProperty("AuthRateLimitSettings", out _));
    }
}
