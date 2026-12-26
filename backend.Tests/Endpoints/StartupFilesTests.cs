using Microsoft.AspNetCore.Hosting;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>A deployment without its prompt templates must not start and quietly write poor prompts into the database.</summary>
public class StartupFilesTests
{
    private static readonly string[] Templates =
    [
        "arena-user-prompt-template.md", "chat-summary-prompt-template.md", "chat-turn-prompt-template.md",
        "system-prompt-template.md"
    ];

    [Fact]
    public void BuildOutput_ContainsEveryPromptTemplate()
    {
        // The files of the backend's build output are copied to the output of the tests that reference it
        var folder = Path.Combine(AppContext.BaseDirectory, "Prompts");

        Assert.Equal(Templates, Directory.GetFiles(folder, "*.md").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.All(Directory.GetFiles(folder, "*.md"), file => Assert.NotEqual(0, new FileInfo(file).Length));
    }

    [Theory]
    [InlineData("arena-user-prompt-template.md")]
    [InlineData("chat-summary-prompt-template.md")]
    [InlineData("chat-turn-prompt-template.md")]
    [InlineData("system-prompt-template.md")]
    public async Task MissingTemplate_StopsTheStartup(string missing)
    {
        var root = Directory.CreateTempSubdirectory("personalab-startup-");
        try
        {
            var prompts = root.CreateSubdirectory("Prompts");
            foreach (var template in Templates.Where(t => t != missing))
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Prompts", template), Path.Combine(prompts.FullName, template));
            }

            await using var factory = new ApiFactory("PersonalitiesTest_neverCreated", new TestSecrets(),
                new Dictionary<string, string?> { ["MongoDbSettings:ConnectionString"] = ApiFactory.UnreachableMongo });
            await using var host = factory.WithWebHostBuilder(builder => builder.UseContentRoot(root.FullName));

            var error = Assert.ThrowsAny<Exception>(() => host.CreateClient()).GetBaseException();
            Assert.IsType<InvalidOperationException>(error);
            Assert.EndsWith($": {missing}.", error.Message);

            // The same folder with all templates starts
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Prompts", missing), Path.Combine(prompts.FullName, missing));
            await using var complete = factory.WithWebHostBuilder(builder => builder.UseContentRoot(root.FullName));
            Assert.True((await complete.CreateClient().GetAsync("/api/health")).IsSuccessStatusCode);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
