using System.IO;

namespace CenterStage.Core.Settings;

/// <summary>Executable-name matching shared by rules, exclusions, and their UI.</summary>
public static class ApplicationName
{
    public static bool IsValid(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var normalized = Normalize(name);
        return normalized.Length <= 255 && normalized.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            Path.GetFileNameWithoutExtension(normalized).Length > 0;
    }

    public static string Normalize(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return string.Empty;
        return (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe").ToLowerInvariant();
    }
}
