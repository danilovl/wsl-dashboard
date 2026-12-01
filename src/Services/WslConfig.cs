using System.IO;

namespace WslDashboard.Services;

/// <summary>One .wslconfig option shown in the settings dialog.</summary>
public sealed class WslOption
{
    public required string Section { get; init; }
    public required string Key { get; init; }
    public required string Hint { get; init; }
    /// <summary>Allowed values (drop-down list); null = free text.</summary>
    public string[]? Choices { get; set; }
    /// <summary>Input check: "size" (8GB), "int" or null.</summary>
    public string? Check { get; init; }
    public string Value { get; set; } = "";

    public bool HasChoices => Choices != null;
    public string Id => $"{Section}.{Key}".ToLowerInvariant();
}

/// <summary>Reads %UserProfile%\.wslconfig and edits single keys, keeping all other lines.</summary>
public static class WslConfig
{
    public static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");

    private static string? SectionOf(string line)
    {
        var t = line.Trim();
        return t.StartsWith('[') && t.EndsWith(']') ? t[1..^1].Trim() : null;
    }

    private static string? KeyOf(string line)
    {
        var t = line.Trim();
        var i = t.IndexOf('=');
        return t.StartsWith('#') || t.StartsWith(';') || i <= 0 ? null : t[..i].Trim();
    }

    private static (int Start, int End) FindSection(List<string> lines, string section)
    {
        var header = lines.FindIndex(l => string.Equals(SectionOf(l), section, StringComparison.OrdinalIgnoreCase));
        if (header < 0) return (-1, -1);
        var end = lines.FindIndex(header + 1, l => SectionOf(l) != null);
        return (header + 1, end < 0 ? lines.Count : end);
    }

    /// <summary>All options that are set; the dictionary key is "section.key" in lower case.</summary>
    public static Dictionary<string, string> Read()
    {
        var result = new Dictionary<string, string>();
        if (!File.Exists(FilePath)) return result;

        var section = "";
        foreach (var line in File.ReadAllLines(FilePath))
        {
            if (SectionOf(line) is { } s)
            {
                section = s;
                continue;
            }
            var key = KeyOf(line);
            if (key != null && section.Length > 0)
                result[$"{section}.{key}".ToLowerInvariant()] = line[(line.IndexOf('=') + 1)..].Trim();
        }
        return result;
    }

    /// <summary>An empty value removes the key (WSL then uses its default).</summary>
    public static void Write(IEnumerable<(string Section, string Key, string Value)> changes)
    {
        var lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath).ToList() : [];

        foreach (var (section, key, raw) in changes)
        {
            var value = raw.Trim();
            var (start, end) = FindSection(lines, section);
            if (start < 0)
            {
                if (value.Length == 0) continue;
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add($"[{section}]");
                start = end = lines.Count;
            }

            var index = -1;
            for (var i = start; i < end; i++)
                if (string.Equals(KeyOf(lines[i]), key, StringComparison.OrdinalIgnoreCase)) { index = i; break; }

            if (value.Length == 0)
            {
                if (index >= 0) lines.RemoveAt(index);
            }
            else if (index >= 0)
            {
                lines[index] = $"{key}={value}";
            }
            else
            {
                // Insert right after the last non-empty line of the section.
                var at = end;
                while (at > start && lines[at - 1].Trim().Length == 0) at--;
                lines.Insert(at, $"{key}={value}");
            }
        }

        File.WriteAllLines(FilePath, lines);
    }
}
