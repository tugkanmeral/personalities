using System.Text.Json;
using Personalities.Api.Models;

namespace Personalities.Api.Services;

public static class SeedPackages
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static List<PersonaPackage> LoadFromFile(string contentRootPath)
    {
        var seedFilePath = Path.Combine(contentRootPath, "Seeds", "seed-packages.json");
        if (!File.Exists(seedFilePath))
        {
            return new List<PersonaPackage>();
        }

        var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(seedFilePath), JsonOptions)
                      ?? new List<Entry>();
        return entries.Select(e => new PersonaPackage
        {
            Id = e.Key,
            DisplayName = e.DisplayName,
            Description = e.Description,
            Category = e.Category,
            IsPublished = e.IsPublished,
            IsDefaultIncluded = e.IsDefaultIncluded
        }).ToList();
    }

    private sealed record Entry(
        string Key, string DisplayName, string Description, string Category, bool IsPublished, bool IsDefaultIncluded);
}
