using System;
using System.Collections.Generic;
using System.Linq;
using CenterStage.Core.Models;

namespace CenterStage.Core;

/// <summary>
/// Statistics tracking for CenterStage operations.
/// </summary>
public class CenteringStatistics
{
    public Guid ResetId { get; set; }
    public Guid Revision { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? PersistenceError { get; set; }
    /// <summary>
    /// Total number of centering attempts (successful + failed).
    /// </summary>
    public int TotalCenteringAttempts { get; set; }

    /// <summary>
    /// Number of successful window centering operations.
    /// </summary>
    public int SuccessfulCenterings { get; set; }

    /// <summary>
    /// Number of failed window centering operations.
    /// </summary>
    public int FailedCenterings { get; set; }

    /// <summary>
    /// Average response time for centering operations.
    /// </summary>
    public TimeSpan AverageResponseTime { get; set; }

    /// <summary>
    /// Timestamp of the last successful centering operation.
    /// </summary>
    public DateTime LastCenteringTime { get; set; }

    /// <summary>
    /// Number of windows that were auto-centered (new window detection).
    /// </summary>
    public int AutoCenteredWindows { get; set; }

    /// <summary>
    /// Number of windows that were manually centered (triple-shift hotkey).
    /// </summary>
    public int ManualCenteredWindows { get; set; }

    /// <summary>
    /// Number of centering attempts that were skipped due to exclusion rules.
    /// </summary>
    public int SkippedDueToExclusions { get; set; }

    /// <summary>
    /// Total uptime of the application.
    /// </summary>
    public TimeSpan Uptime { get; set; }

    /// <summary>
    /// Per-application centering counts (process name -> count).
    /// Tracks which applications have been centered most frequently.
    /// </summary>
    public Dictionary<string, int> ApplicationCounts { get; set; } = new();

    /// <summary>
    /// Historical record of centering events for timeline visualization.
    /// Limited to last 30 days to prevent unbounded growth.
    /// </summary>
    public List<CenteringEvent> CenteringEvents { get; set; } = new();

    /// <summary>
    /// Gets the success rate as a percentage (0-100).
    /// </summary>
    public double SuccessRate => TotalCenteringAttempts > 0
        ? (SuccessfulCenterings * 100.0 / TotalCenteringAttempts)
        : 0.0;

    /// <summary>
    /// Gets centering events within a specific time range.
    /// </summary>
    /// <param name="start">Start of the time range (inclusive).</param>
    /// <param name="end">End of the time range (exclusive).</param>
    /// <returns>List of events within the specified range.</returns>
    public List<CenteringEvent> GetEventsByTimeRange(DateTime start, DateTime end)
        => GetEventsByTimeRange(new DateTimeOffset(start.ToUniversalTime()), new DateTimeOffset(end.ToUniversalTime()));

    /// <summary>Compares instants in UTC using a half-open range, independent of the host time zone.</summary>
    public List<CenteringEvent> GetEventsByTimeRange(DateTimeOffset start, DateTimeOffset end)
    {
        if (end < start) throw new ArgumentException("The end must not precede the start.", nameof(end));
        return CenteringEvents
            .Where(e => e.UtcTimestamp >= start.UtcDateTime && e.UtcTimestamp < end.UtcDateTime)
            .OrderBy(e => e.UtcTimestamp)
            .ToList();
    }

    /// <summary>
    /// Removes events older than the specified number of days.
    /// </summary>
    /// <param name="maxDays">Maximum age of events to keep (default: 30 days).</param>
    /// <returns>Number of events removed.</returns>
    public int PruneOldEvents(int maxDays = 30)
    {
        var cutoffDate = DateTime.UtcNow.AddDays(-maxDays);
        var initialCount = CenteringEvents.Count;

        CenteringEvents.RemoveAll(e => e.UtcTimestamp < cutoffDate);

        // Also enforce maximum event limit (50,000 events)
        const int maxEvents = 50000;
        if (CenteringEvents.Count > maxEvents)
        {
            // Keep the most recent events
            CenteringEvents = CenteringEvents
                .OrderByDescending(e => e.UtcTimestamp)
                .Take(maxEvents)
                .OrderBy(e => e.UtcTimestamp)
                .ToList();
        }

        return initialCount - CenteringEvents.Count;
    }

    /// <summary>
    /// Resets all statistics to zero/default values.
    /// </summary>
    public void Reset()
    {
        TotalCenteringAttempts = 0;
        SuccessfulCenterings = 0;
        FailedCenterings = 0;
        AverageResponseTime = TimeSpan.Zero;
        LastCenteringTime = default;
        AutoCenteredWindows = 0;
        ManualCenteredWindows = 0;
        SkippedDueToExclusions = 0;
        Uptime = TimeSpan.Zero;
        ApplicationCounts.Clear();
        CenteringEvents.Clear();
    }

    // An acknowledged snapshot belongs to this writer only. Never subtract another desktop's counters.
    internal CenteringStatistics ChangesSince(CenteringStatistics? acknowledged)
    {
        if (acknowledged == null || acknowledged.ResetId != ResetId) return Clone();
        var attempts = TotalCenteringAttempts - acknowledged.TotalCenteringAttempts;
        var change = new CenteringStatistics
        {
            ResetId = ResetId, TotalCenteringAttempts = attempts,
            SuccessfulCenterings = SuccessfulCenterings - acknowledged.SuccessfulCenterings,
            FailedCenterings = FailedCenterings - acknowledged.FailedCenterings,
            AutoCenteredWindows = AutoCenteredWindows - acknowledged.AutoCenteredWindows,
            ManualCenteredWindows = ManualCenteredWindows - acknowledged.ManualCenteredWindows,
            SkippedDueToExclusions = SkippedDueToExclusions - acknowledged.SkippedDueToExclusions
        };
        if (attempts == 0) return change;
        var ticks = (decimal)AverageResponseTime.Ticks * TotalCenteringAttempts -
                    (decimal)acknowledged.AverageResponseTime.Ticks * acknowledged.TotalCenteringAttempts;
        change.AverageResponseTime = TimeSpan.FromTicks((long)Math.Max(0, ticks / attempts));
        if (change.SuccessfulCenterings > 0) change.LastCenteringTime = LastCenteringTime;
        foreach (var (name, count) in ApplicationCounts)
        {
            var added = count - acknowledged.ApplicationCounts.GetValueOrDefault(name);
            if (added > 0) change.ApplicationCounts[name] = added;
        }
        change.CenteringEvents = CenteringEvents.Where(e => e.SessionSequence > acknowledged.TotalCenteringAttempts)
            .Select(CloneEvent).ToList();
        return change;
    }

    internal static CenteringStatistics Combine(CenteringStatistics? history, CenteringStatistics activity)
    {
        var result = activity.Clone();
        if (history == null) return result;
        var total = checked(history.TotalCenteringAttempts + activity.TotalCenteringAttempts);
        if (total > 0)
            result.AverageResponseTime = TimeSpan.FromTicks((long)(
                ((decimal)history.AverageResponseTime.Ticks * history.TotalCenteringAttempts +
                 (decimal)activity.AverageResponseTime.Ticks * activity.TotalCenteringAttempts) / total));
        result.TotalCenteringAttempts = total;
        result.SuccessfulCenterings += history.SuccessfulCenterings;
        result.FailedCenterings += history.FailedCenterings;
        result.ManualCenteredWindows += history.ManualCenteredWindows;
        result.AutoCenteredWindows += history.AutoCenteredWindows;
        result.SkippedDueToExclusions += history.SkippedDueToExclusions;
        if (history.LastCenteringTime > result.LastCenteringTime) result.LastCenteringTime = history.LastCenteringTime;
        foreach (var (name, count) in history.ApplicationCounts)
            result.ApplicationCounts[name] = checked(result.ApplicationCounts.GetValueOrDefault(name) + count);
        result.CenteringEvents.InsertRange(0, history.CenteringEvents.Select(CloneEvent));
        result.PruneOldEvents();
        return result;
    }

    private static CenteringEvent CloneEvent(CenteringEvent item) => new()
    {
        Timestamp = item.Timestamp, ProcessName = item.ProcessName, SessionSequence = item.SessionSequence,
        WasSuccessful = item.WasSuccessful, IsManual = item.IsManual
    };

    /// <summary>
    /// Creates a copy of the current statistics.
    /// </summary>
    public CenteringStatistics Clone()
    {
        var result = CopyCounters();
        result.CenteringEvents = CenteringEvents.Select(CloneEvent).ToList();
        return result;
    }

    internal CenteringStatistics CopyCounters()
    {
        return new CenteringStatistics
        {
            ResetId = ResetId, Revision = Revision,
            TotalCenteringAttempts = TotalCenteringAttempts,
            SuccessfulCenterings = SuccessfulCenterings,
            FailedCenterings = FailedCenterings,
            AverageResponseTime = AverageResponseTime,
            LastCenteringTime = LastCenteringTime,
            AutoCenteredWindows = AutoCenteredWindows,
            ManualCenteredWindows = ManualCenteredWindows,
            SkippedDueToExclusions = SkippedDueToExclusions,
            Uptime = Uptime,
            PersistenceError = PersistenceError,
            ApplicationCounts = new Dictionary<string, int>(ApplicationCounts)
        };
    }
}
