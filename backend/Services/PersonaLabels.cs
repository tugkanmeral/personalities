using System.Globalization;
using System.Text;

namespace Personalities.Api.Services;

/// <summary>Keeps persona labels in kebab-case, so a label can equal a persona package key.</summary>
public static class PersonaLabels
{
    public const int MaxLength = 64;

    public static List<string> Normalize(IEnumerable<string?>? labels) =>
        (labels ?? Enumerable.Empty<string?>())
            .Select(ToKey)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>True for a kebab-case key that is stored exactly as it is written.</summary>
    public static bool IsKey(string? value) => value != null && ToKey(value) == value;

    /// <summary>"Türkiye / İstanbul" becomes "turkiye-istanbul"; null when nothing usable is left.</summary>
    public static string? ToKey(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        var key = new StringBuilder();
        // The dotless i has no decomposition; all other accented letters split into letter + mark
        foreach (var c in label.Replace('ı', 'i').Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                key.Append(char.ToLowerInvariant(c));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark &&
                     key.Length > 0 && key[^1] != '-')
            {
                key.Append('-');
            }
        }

        var result = key.ToString();
        result = (result.Length > MaxLength ? result[..MaxLength] : result).Trim('-');
        return result.Length == 0 ? null : result;
    }
}
