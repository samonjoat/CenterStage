using System;
using System.IO;
using System.Linq;
using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.Core.Settings;
using Xunit;

namespace CenterStage.Core.Tests;

public sealed class StatisticsStoreTests : IDisposable
{
    // Each test gets its own temp stats file so tests never touch the real %APPDATA% stats
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    private string StatsPath => Path.Combine(_tempDirectory, "statistics.json");

    private StatisticsStore CreateStore() => new(statsPath: StatsPath);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingMarker_PostResetBackupBlocksLegacyHistoryRegardlessOfUtf8Preamble(bool preamble)
    {
        var store = CreateStore();
        var id = store.ResetHistory();
        var backup = StatsPath + ".bak";
        File.WriteAllText(backup, File.ReadAllText(StatsPath), new System.Text.UTF8Encoding(preamble));
        var saved = File.ReadAllBytes(backup);
        File.Delete(StatsPath + ".reset");
        File.WriteAllText(StatsPath, "{\"totalCenteringAttempts\":9}");

        Assert.Equal(0, store.LoadStats().TotalCenteringAttempts);
        Assert.NotNull(store.LastError);
        Assert.ThrowsAny<IOException>(() => store.SaveStats(new CenteringStatistics()));
        Assert.Equal(saved, File.ReadAllBytes(backup));
        File.WriteAllText(StatsPath + ".reset", id.ToString("N"));
        Assert.Equal(id, store.LoadStats().ResetId);
        Assert.Null(store.LastError);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SavingAfterResetNeverPromotesRestoredPreResetHistoryToBackup(bool fullSnapshot)
    {
        var store = CreateStore();
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 9 });
        var stale = File.ReadAllBytes(StatsPath);
        var id = store.ResetHistory();
        File.WriteAllBytes(StatsPath, stale);

        var activity = new CenteringStatistics { ResetId = id, TotalCenteringAttempts = 1 };
        if (fullSnapshot) store.SaveStats(activity);
        else store.ApplyChanges(activity, out _);

        Assert.Equal(1, CreateStore().LoadStats().TotalCenteringAttempts);
        Assert.False(File.Exists(StatsPath + ".bak"));
        store.SaveStats(new CenteringStatistics { ResetId = id, TotalCenteringAttempts = 2 });
        File.Delete(StatsPath);
        Assert.Equal(1, CreateStore().LoadStats().TotalCenteringAttempts);
    }

    [Fact]
    public void ImpossibleCounts_UseValidLegacyBackup()
    {
        Directory.CreateDirectory(_tempDirectory);
        File.WriteAllText(StatsPath, "{\"totalCenteringAttempts\":1,\"successfulCenterings\":3}");
        File.WriteAllText(StatsPath + ".bak", "{\"totalCenteringAttempts\":10,\"successfulCenterings\":8}");
        var store = CreateStore();
        Assert.Equal(80, store.LoadStats().SuccessRate);
        Assert.NotNull(store.LastError);
    }

    [Fact]
    public void OversizedSave_LeavesReadablePrimaryIntact()
    {
        var store = new StatisticsStore(statsPath: StatsPath) { MaximumBytes = 1024 };
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 1 });
        var before = File.ReadAllBytes(StatsPath);
        var large = new CenteringStatistics();
        large.ApplicationCounts[new string('a', 1024)] = 1;
        Assert.Throws<System.Text.Json.JsonException>(() => store.SaveStats(large));
        Assert.Equal(before, File.ReadAllBytes(StatsPath));
    }

    [Fact]
    public void Saving_PrunesAnOwnedCopy_WithoutMutatingTheCaller()
    {
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = DateTime.UtcNow.AddDays(-40), ProcessName = "old.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = DateTime.UtcNow, ProcessName = "new.exe" });
        var store = CreateStore();
        store.SaveStats(stats);
        Assert.Equal(2, stats.CenteringEvents.Count);
        Assert.Equal("new.exe", Assert.Single(store.LoadStats().CenteringEvents).ProcessName);
    }

    [Fact]
    public void CorruptPrimary_RecoversBackup_AndPreservesItOnTheNextSave()
    {
        var store = CreateStore();
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 5 });
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 6 });
        var backup = File.ReadAllText(StatsPath + ".bak");
        File.WriteAllText(StatsPath, "partial write");
        var recovered = CreateStore();
        Assert.Equal(5, recovered.LoadStats().TotalCenteringAttempts);
        Assert.NotNull(recovered.LastError);
        recovered.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 7 });
        Assert.Equal(backup, File.ReadAllText(StatsPath + ".bak"));
        Assert.Equal(7, CreateStore().LoadStats().TotalCenteringAttempts);
        Assert.Null(recovered.LastError);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"centeringEvents\":null}")]
    [InlineData("{\"applicationCounts\":null}")]
    [InlineData("{\"totalCenteringAttempts\":-1}")]
    public void InvalidStatistics_AreReported_AndTheSourceIsPreserved(string json)
    {
        Directory.CreateDirectory(_tempDirectory);
        File.WriteAllText(StatsPath, json);
        var store = CreateStore();
        Assert.Equal(0, store.LoadStats().TotalCenteringAttempts);
        Assert.NotNull(store.LastError);
        Assert.Equal(json, File.ReadAllText(StatsPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SaveStats_SerializesCenteringEventsToJson()
    {
        // Arrange
        var store = CreateStore();
        var now = DateTime.UtcNow;
        var stats = new CenteringStatistics
        {
            TotalCenteringAttempts = 10,
            SuccessfulCenterings = 8
        };
        
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = now.AddHours(-2),
            ProcessName = "chrome.exe",
            WasSuccessful = true,
            IsManual = false
        });
        
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = now.AddHours(-1),
            ProcessName = "notepad.exe",
            WasSuccessful = true,
            IsManual = true
        });

        // Act
        store.SaveStats(stats);

        // Assert
        var loadedStats = store.LoadStats();
        Assert.Equal(2, loadedStats.CenteringEvents.Count);
        Assert.Equal("chrome.exe", loadedStats.CenteringEvents[0].ProcessName);
        Assert.True(loadedStats.CenteringEvents[0].WasSuccessful);
        Assert.False(loadedStats.CenteringEvents[0].IsManual);
        Assert.Equal("notepad.exe", loadedStats.CenteringEvents[1].ProcessName);
        Assert.True(loadedStats.CenteringEvents[1].IsManual);
    }

    [Fact]
    public void LoadStats_ReturnsEmptyStatsWhenNoDataSaved()
    {
        // Arrange
        var store = CreateStore();

        // Act
        var stats = store.LoadStats();

        // Assert
        Assert.NotNull(stats);
        Assert.Equal(0, stats.TotalCenteringAttempts);
        Assert.NotNull(stats.CenteringEvents);
    }

    [Fact]
    public void SaveStats_AutomaticallyPrunesOldEvents()
    {
        // Arrange
        var store = CreateStore();
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
        // Add events older than 30 days
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = now.AddDays(-35),
            ProcessName = "old.exe",
            WasSuccessful = true,
            IsManual = false
        });
        
        // Add recent events
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = now.AddDays(-5),
            ProcessName = "recent.exe",
            WasSuccessful = true,
            IsManual = false
        });

        // Act
        store.SaveStats(stats);
        var loadedStats = store.LoadStats();

        // Assert
        Assert.Single(loadedStats.CenteringEvents);
        Assert.Equal("recent.exe", loadedStats.CenteringEvents[0].ProcessName);
    }

    [Fact]
    public void SaveStats_PreservesAllStatisticsFields()
    {
        // Arrange
        var store = CreateStore();
        var stats = new CenteringStatistics
        {
            TotalCenteringAttempts = 100,
            SuccessfulCenterings = 95,
            FailedCenterings = 5,
            AverageResponseTime = TimeSpan.FromMilliseconds(25.5),
            LastCenteringTime = new DateTime(2025, 10, 22, 14, 30, 0, DateTimeKind.Utc),
            AutoCenteredWindows = 80,
            ManualCenteredWindows = 15,
            SkippedDueToExclusions = 10
        };
        
        stats.ApplicationCounts["chrome.exe"] = 50;
        stats.ApplicationCounts["notepad.exe"] = 30;
        
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = DateTime.UtcNow,
            ProcessName = "chrome.exe",
            WasSuccessful = true,
            IsManual = false
        });

        // Act
        store.SaveStats(stats);
        var loadedStats = store.LoadStats();

        // Assert
        Assert.Equal(100, loadedStats.TotalCenteringAttempts);
        Assert.Equal(95, loadedStats.SuccessfulCenterings);
        Assert.Equal(5, loadedStats.FailedCenterings);
        Assert.Equal(TimeSpan.FromMilliseconds(25.5), loadedStats.AverageResponseTime);
        Assert.Equal(80, loadedStats.AutoCenteredWindows);
        Assert.Equal(15, loadedStats.ManualCenteredWindows);
        Assert.Equal(10, loadedStats.SkippedDueToExclusions);
        Assert.Equal(2, loadedStats.ApplicationCounts.Count);
        Assert.Equal(50, loadedStats.ApplicationCounts["chrome.exe"]);
        Assert.Equal(30, loadedStats.ApplicationCounts["notepad.exe"]);
        Assert.Single(loadedStats.CenteringEvents);
    }

    [Fact]
    public void LoadStats_HandlesBackwardCompatibility()
    {
        // Arrange - Create a stats file without CenteringEvents field (old format)
        var store = CreateStore();
        
        // First save some stats to create the file
        var initialStats = new CenteringStatistics
        {
            TotalCenteringAttempts = 50,
            SuccessfulCenterings = 45,
            FailedCenterings = 5
        };
        initialStats.ApplicationCounts["chrome.exe"] = 25;
        initialStats.ApplicationCounts["notepad.exe"] = 20;
        
        store.SaveStats(initialStats);

        // Act - Load the stats (should handle missing CenteringEvents gracefully)
        var stats = store.LoadStats();

        // Assert
        Assert.Equal(50, stats.TotalCenteringAttempts);
        Assert.Equal(45, stats.SuccessfulCenterings);
        Assert.NotNull(stats.CenteringEvents); // Should default to empty list, not null
    }

    [Fact]
    public void SaveStats_HandlesEmptyEventsList()
    {
        // Arrange
        var store = CreateStore();
        var stats = new CenteringStatistics
        {
            TotalCenteringAttempts = 10,
            SuccessfulCenterings = 8
        };
        // CenteringEvents is empty by default

        // Act & Assert - Should not throw
        store.SaveStats(stats);
        var loadedStats = store.LoadStats();
        
        Assert.Empty(loadedStats.CenteringEvents);
    }
}
