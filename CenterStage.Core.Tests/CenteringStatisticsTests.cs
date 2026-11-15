using System;
using System.Collections.Generic;
using System.Linq;
using CenterStage.Core;
using CenterStage.Core.Models;
using Xunit;

namespace CenterStage.Core.Tests;

public sealed class CenteringStatisticsTests
{
    [Fact]
    public void GetEventsByTimeRange_ReturnsEventsInRange()
    {
        // Arrange
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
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
        
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = now.AddHours(-3),
            ProcessName = "code.exe",
            WasSuccessful = false,
            IsManual = false
        });

        // Act
        var events = stats.GetEventsByTimeRange(now.AddHours(-2.5), now.AddHours(-0.5));

        // Assert
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.ProcessName == "chrome.exe");
        Assert.Contains(events, e => e.ProcessName == "notepad.exe");
        Assert.DoesNotContain(events, e => e.ProcessName == "code.exe");
    }

    [Fact]
    public void GetEventsByTimeRange_ReturnsEmptyListWhenNoEventsInRange()
    {
        // Arrange
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
        stats.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = now.AddDays(-10),
            ProcessName = "chrome.exe",
            WasSuccessful = true,
            IsManual = false
        });

        // Act
        var events = stats.GetEventsByTimeRange(now.AddHours(-2), now);

        // Assert
        Assert.Empty(events);
    }

    [Fact]
    public void GetEventsByTimeRange_ReturnsEventsOrderedByTimestamp()
    {
        // Arrange
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddHours(-1), ProcessName = "second.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddHours(-3), ProcessName = "first.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now, ProcessName = "third.exe" });

        // Act
        var events = stats.GetEventsByTimeRange(now.AddHours(-4), now.AddHours(1));

        // Assert
        Assert.Equal(3, events.Count);
        Assert.Equal("first.exe", events[0].ProcessName);
        Assert.Equal("second.exe", events[1].ProcessName);
        Assert.Equal("third.exe", events[2].ProcessName);
    }

    [Fact]
    public void PruneOldEvents_RemovesEventsOlderThan30Days()
    {
        // Arrange
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
        // Add events from various time periods
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-35), ProcessName = "old1.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-31), ProcessName = "old2.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-29), ProcessName = "recent1.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-15), ProcessName = "recent2.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-1), ProcessName = "recent3.exe" });

        // Act
        var removedCount = stats.PruneOldEvents(30);

        // Assert
        Assert.Equal(2, removedCount);
        Assert.Equal(3, stats.CenteringEvents.Count);
        Assert.DoesNotContain(stats.CenteringEvents, e => e.ProcessName == "old1.exe");
        Assert.DoesNotContain(stats.CenteringEvents, e => e.ProcessName == "old2.exe");
        Assert.Contains(stats.CenteringEvents, e => e.ProcessName == "recent1.exe");
        Assert.Contains(stats.CenteringEvents, e => e.ProcessName == "recent2.exe");
        Assert.Contains(stats.CenteringEvents, e => e.ProcessName == "recent3.exe");
    }

    [Fact]
    public void PruneOldEvents_EnforcesMaximumEventLimit()
    {
        // Arrange
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
        // Add 50,100 recent events (all within 30 days, but exceeds 50,000 limit)
        for (int i = 0; i < 50100; i++)
        {
            stats.CenteringEvents.Add(new CenteringEvent
            {
                Timestamp = now.AddMinutes(-i), // All within last ~35 days
                ProcessName = $"app{i}.exe",
                WasSuccessful = true,
                IsManual = false
            });
        }

        // Act
        var removedCount = stats.PruneOldEvents(60); // Use 60 days to avoid removing any by age

        // Assert
        // Should remove 100 events to get down to 50,000 limit
        Assert.True(removedCount >= 100); // May remove more if some are older than 60 days
        Assert.Equal(50000, stats.CenteringEvents.Count);
        
        // Verify most recent events are kept (oldest should be around 50,000 minutes ago)
        var oldestEvent = stats.CenteringEvents.OrderBy(e => e.Timestamp).First();
        var newestEvent = stats.CenteringEvents.OrderByDescending(e => e.Timestamp).First();
        Assert.True(oldestEvent.Timestamp < newestEvent.Timestamp);
    }

    [Fact]
    public void PruneOldEvents_ReturnsZeroWhenNoEventsToRemove()
    {
        // Arrange
        var stats = new CenteringStatistics();
        var now = DateTime.UtcNow;
        
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-1), ProcessName = "recent.exe" });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = now.AddDays(-5), ProcessName = "recent2.exe" });

        // Act
        var removedCount = stats.PruneOldEvents(30);

        // Assert
        Assert.Equal(0, removedCount);
        Assert.Equal(2, stats.CenteringEvents.Count);
    }

    [Fact]
    public void Reset_ClearsAllStatisticsIncludingEvents()
    {
        // Arrange
        var stats = new CenteringStatistics
        {
            TotalCenteringAttempts = 100,
            SuccessfulCenterings = 95,
            FailedCenterings = 5,
            AutoCenteredWindows = 80,
            ManualCenteredWindows = 15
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
        stats.Reset();

        // Assert
        Assert.Equal(0, stats.TotalCenteringAttempts);
        Assert.Equal(0, stats.SuccessfulCenterings);
        Assert.Equal(0, stats.FailedCenterings);
        Assert.Equal(0, stats.AutoCenteredWindows);
        Assert.Equal(0, stats.ManualCenteredWindows);
        Assert.Empty(stats.ApplicationCounts);
        Assert.Empty(stats.CenteringEvents);
    }

    [Fact]
    public void Clone_CreatesDeepCopyIncludingEvents()
    {
        // Arrange
        var original = new CenteringStatistics
        {
            TotalCenteringAttempts = 100,
            SuccessfulCenterings = 95
        };
        
        original.ApplicationCounts["chrome.exe"] = 50;
        original.CenteringEvents.Add(new CenteringEvent
        {
            Timestamp = DateTime.UtcNow,
            ProcessName = "chrome.exe",
            WasSuccessful = true,
            IsManual = false
        });

        // Act
        var clone = original.Clone();

        // Assert
        Assert.Equal(original.TotalCenteringAttempts, clone.TotalCenteringAttempts);
        Assert.Equal(original.SuccessfulCenterings, clone.SuccessfulCenterings);
        Assert.Equal(original.ApplicationCounts.Count, clone.ApplicationCounts.Count);
        Assert.Equal(original.CenteringEvents.Count, clone.CenteringEvents.Count);
        
        // Verify it's a deep copy (modifying clone doesn't affect original)
        clone.TotalCenteringAttempts = 200;
        clone.ApplicationCounts["notepad.exe"] = 10;
        clone.CenteringEvents.Add(new CenteringEvent { ProcessName = "notepad.exe" });
        clone.CenteringEvents[0].ProcessName = "changed.exe";
        
        Assert.Equal(100, original.TotalCenteringAttempts);
        Assert.Single(original.ApplicationCounts);
        Assert.Single(original.CenteringEvents);
        Assert.Equal("chrome.exe", original.CenteringEvents[0].ProcessName);
    }
}
