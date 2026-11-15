using System.IO;

namespace CenterStage.Core;

/// <summary>Canonical locations for this new application's local data; no legacy import.</summary>
internal static class ApplicationDataPaths
{
    public static string DirectoryPath => GetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
    public static string GetDirectory(string applicationDataRoot) => Path.Combine(applicationDataRoot, "CenterStage");
    public static string GetSettingsPath(string applicationDataRoot) => Path.Combine(GetDirectory(applicationDataRoot), "settings.json");
    public static string GetStatisticsPath(string applicationDataRoot) => Path.Combine(GetDirectory(applicationDataRoot), "statistics.json");
}
