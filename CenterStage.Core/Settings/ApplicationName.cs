using System.IO;

namespace CenterStage.Core.Settings;

/// <summary>Executable-name matching shared by rules, exclusions, and their UI.</summary>
public static class ApplicationName
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = "Chrome",
        ["msedge.exe"] = "Microsoft Edge",
        ["firefox.exe"] = "Firefox",
        ["code.exe"] = "Visual Studio Code",
        ["notepad.exe"] = "Notepad",
        ["calc.exe"] = "Calculator",
        ["winword.exe"] = "Microsoft Word",
        ["excel.exe"] = "Microsoft Excel",
        ["powerpnt.exe"] = "PowerPoint",
        ["devenv.exe"] = "Visual Studio",
        ["explorer.exe"] = "File Explorer",
        ["mstsc.exe"] = "Remote Desktop",
        ["teams.exe"] = "Microsoft Teams",
        ["discord.exe"] = "Discord",
        ["slack.exe"] = "Slack",
        ["spotify.exe"] = "Spotify",
        ["vlc.exe"] = "VLC Media Player",
        ["photoshop.exe"] = "Photoshop",
        ["cmd.exe"] = "Command Prompt",
        ["powershell.exe"] = "PowerShell",
        ["pwsh.exe"] = "PowerShell",
    };

    public static string DisplayName(string executable)
    {
        if (string.IsNullOrEmpty(executable) || executable == "Unknown") return "Application";
        if (Names.TryGetValue(executable, out var friendly)) return friendly;
        var name = Path.GetFileNameWithoutExtension(executable);
        return string.IsNullOrEmpty(name) ? "Application" : char.ToUpper(name[0]) + name[1..];
    }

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
