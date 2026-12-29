using System.Text.Json;
using System.Text.RegularExpressions;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>
/// Reads the interfaces of frontend-shared/types.ts and compares real answers with them. Understands what that file
/// uses: named interfaces, extends, arrays, unions, literals and Record&lt;string, T&gt;; anything else throws.
/// </summary>
public sealed class TypeScriptTypes
{
    private sealed record Field(string Name, bool Optional, string Type);

    private readonly Dictionary<string, List<Field>> _interfaces = new();
    private readonly Dictionary<string, string> _aliases = new();

    public static TypeScriptTypes OfFrontend() => new(File.ReadAllText(Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "frontend-shared", "types.ts"))));

    public TypeScriptTypes(string source)
    {
        source = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\n]*", "");
        foreach (Match alias in Regex.Matches(source, @"export type (\w+) = ([^;]+);"))
        {
            _aliases[alias.Groups[1].Value] = alias.Groups[2].Value;
        }

        foreach (Match match in Regex.Matches(source, @"export interface (\w+)(?: extends (\w+))? \{([^}]*)\}"))
        {
            var inherited = match.Groups[2].Success ? _interfaces[match.Groups[2].Value] : [];
            var own = match.Groups[3].Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Regex.Match(line, @"^(\w+)(\??): (.+)$"))
                .Select(f => f.Success
                    ? new Field(f.Groups[1].Value, f.Groups[2].Length > 0, f.Groups[3].Value)
                    : throw new NotSupportedException($"A field of {match.Groups[1].Value} was not understood."))
                .ToList();
            _interfaces[match.Groups[1].Value] = [.. inherited.ExceptBy(own.Select(f => f.Name), f => f.Name), .. own];
        }
    }

    /// <summary>
    /// Every way in which the JSON breaks the type, including properties the type does not have. A null in an optional
    /// field is accepted: the API writes null where TypeScript leaves the field out, and the UI treats both alike.
    /// </summary>
    public List<string> Mismatches(string type, JsonElement json)
    {
        var problems = new List<string>();
        Check(type, json, type, problems);
        return problems;
    }

    private void Check(string type, JsonElement json, string at, List<string> problems)
    {
        type = type.Trim();
        if (type.Contains('|') && !type.StartsWith("Record<", StringComparison.Ordinal))
        {
            var options = type.Split('|');
            if (!options.Any(option => { var tried = new List<string>(); Check(option, json, at, tried); return tried.Count == 0; }))
            {
                problems.Add($"{at}: {json.GetRawText()} is not {type}");
            }
        }
        else if (type.EndsWith("[]", StringComparison.Ordinal))
        {
            if (!Is(JsonValueKind.Array)) return;
            foreach (var (item, i) in json.EnumerateArray().Select((item, i) => (item, i)))
            {
                Check(type[..^2], item, $"{at}[{i}]", problems);
            }
        }
        else if (Regex.Match(type, @"^Record<string, (.+)>$") is { Success: true } record)
        {
            if (!Is(JsonValueKind.Object)) return;
            foreach (var entry in json.EnumerateObject())
            {
                Check(record.Groups[1].Value, entry.Value, $"{at}.{entry.Name}", problems);
            }
        }
        else if (type.StartsWith('\''))
        {
            if (json.ValueKind != JsonValueKind.String || json.GetString() != type.Trim('\''))
            {
                problems.Add($"{at}: {json.GetRawText()} is not {type}");
            }
        }
        else if (_aliases.TryGetValue(type, out var alias))
        {
            Check(alias, json, at, problems);
        }
        else if (_interfaces.TryGetValue(type, out var fields))
        {
            if (!Is(JsonValueKind.Object)) return;
            foreach (var field in fields)
            {
                var present = json.TryGetProperty(field.Name, out var value);
                if (field.Optional && (!present || value.ValueKind == JsonValueKind.Null))
                {
                    continue;
                }

                if (present)
                {
                    Check(field.Type, value, $"{at}.{field.Name}", problems);
                }
                else
                {
                    problems.Add($"{at}.{field.Name} is missing");
                }
            }

            problems.AddRange(json.EnumerateObject().Select(p => p.Name).Except(fields.Select(f => f.Name))
                .Select(name => $"{at}.{name} is not in {type}"));
        }
        else
        {
            _ = type switch
            {
                "string" => Is(JsonValueKind.String),
                "number" => Is(JsonValueKind.Number),
                "boolean" => Is(JsonValueKind.True, JsonValueKind.False),
                "null" => Is(JsonValueKind.Null),
                _ => throw new NotSupportedException($"The type {type} was not understood.")
            };
        }

        bool Is(params JsonValueKind[] kinds)
        {
            if (kinds.Contains(json.ValueKind))
            {
                return true;
            }

            problems.Add($"{at}: {json.GetRawText()} is not {type}");
            return false;
        }
    }
}
