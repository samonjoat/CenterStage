using System.IO;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class ApplicationDataPathsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void DefaultSettings_UseOnlyTheCenterStageDataDirectory()
    {
        using var service = new SettingsService(null, null, null, _root);
        var expected = Path.Combine(_root, "CenterStage", "settings.json");
        Assert.Equal(expected, service.SettingsPath);
        service.UpdateSettings(value => { value.Hotkey = "Control"; value.StartWithWindows = false; });
        Assert.True(File.Exists(expected));
        Assert.Equal(new[] { "CenterStage" }, Directory.GetDirectories(_root).Select(Path.GetFileName));
        Assert.Contains("Control", File.ReadAllText(expected));
    }

    [Fact]
    public void DefaultStatistics_AreActuallyWrittenUnderCenterStage()
    {
        var store = new StatisticsStore(null, null, _root);
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 3, SuccessfulCenterings = 3 });
        var expected = Path.Combine(_root, "CenterStage", "statistics.json");
        Assert.True(File.Exists(expected), "Default statistics must be saved under the CenterStage folder.");
        Assert.Equal(new[] { "CenterStage" }, Directory.GetDirectories(_root).Select(Path.GetFileName));
        Assert.Contains("\"totalCenteringAttempts\": 3", File.ReadAllText(expected));
    }

    [Fact]
    public void ExplicitStoragePaths_ArePreservedWithoutAddingAProductSubdirectory()
    {
        var settingsPath = Path.Combine(_root, "owned-settings.json");
        var statsPath = Path.Combine(_root, "owned-stats.json");
        using var settings = new SettingsService(settingsPath, null, null, Path.Combine(_root, "unused"));
        var stats = new StatisticsStore(null, statsPath, Path.Combine(_root, "unused"));
        settings.SaveSettings(new AppSettings { StartWithWindows = false });
        stats.SaveStats(new CenteringStatistics());
        Assert.Equal(settingsPath, settings.SettingsPath);
        Assert.True(File.Exists(settingsPath));
        Assert.True(File.Exists(statsPath));
        Assert.Empty(Directory.GetDirectories(_root));
    }

    [Fact]
    public void DefaultLogDirectory_AlreadyUsesCenterStage()
    {
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CenterStage"),
            new DebugLogOptions().DirectoryPath);
    }

    [Fact]
    public void FreshApplication_DoesNotImportDataFromOtherProductDirectories()
    {
        var other = Path.Combine(_root, "OtherProduct");
        Directory.CreateDirectory(other);
        const string previousSettings = "{\"hotkey\":\"Control\",\"isEnabled\":false}";
        const string previousStatistics = "{\"totalCenteringAttempts\":99,\"successfulCenterings\":99}";
        File.WriteAllText(Path.Combine(other, "settings.json"), previousSettings);
        File.WriteAllText(Path.Combine(other, "statistics.json"), previousStatistics);
        using var settings = new SettingsService(null, null, null, _root);
        var stats = new StatisticsStore(null, null, _root);
        Assert.Equal("Shift", settings.LoadSettings().Hotkey);
        Assert.True(settings.LoadSettings().IsEnabled);
        Assert.Equal(0, stats.LoadStats().TotalCenteringAttempts);
        Assert.False(Directory.Exists(Path.Combine(_root, "CenterStage")));
        Assert.Equal(previousSettings, File.ReadAllText(Path.Combine(other, "settings.json")));
        Assert.Equal(previousStatistics, File.ReadAllText(Path.Combine(other, "statistics.json")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
