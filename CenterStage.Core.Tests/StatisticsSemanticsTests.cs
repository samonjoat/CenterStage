using CenterStage.Core.Models;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class StatisticsSemanticsTests : IDisposable
{
    private readonly TempDir _dir = new();

    [Theory]
    [InlineData(1)]
    [InlineData(-8)]
    [InlineData(5.5)]
    public void DateRange_UsesUtcInstantsAndHalfOpenLocalDayBoundaries(double hours)
    {
        var start = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.FromHours(hours));
        var end = start.AddDays(1);
        var stats = new CenteringStatistics();
        foreach (var stamp in new[] { start.AddTicks(-1), start, end.AddTicks(-1), end })
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = stamp.UtcDateTime });
        var events = stats.GetEventsByTimeRange(start, end);
        Assert.Equal(2, events.Count);
        Assert.Equal(start.UtcDateTime, events[0].Timestamp);
        Assert.Equal(end.UtcDateTime.AddTicks(-1), events[1].Timestamp);
    }

    [Fact]
    public void LocalDateTimeBounds_AreConvertedBeforeComparison_WithUtcStoredEvents()
    {
        var start = DateTime.SpecifyKind(new DateTime(2026, 1, 2), DateTimeKind.Local);
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = start.ToUniversalTime() });
        Assert.Single(stats.GetEventsByTimeRange(start, start.AddDays(1)));
        Assert.Empty(stats.GetEventsByTimeRange(start.AddDays(-1), start));
    }

    [Fact]
    public void UnspecifiedStoredTimestamp_UsesTheDocumentedUtcContract()
    {
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = new DateTime(2026, 1, 2) });
        Assert.Single(stats.GetEventsByTimeRange(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void LastCenteringTime_ChangesOnlyForSuccessfulPlacement()
    {
        using var settings = new SettingsService(_dir.File("settings.json"));
        var unused = new ThrowingNativeServices("Rejected targets must not reach native mechanics.", CenteringEligibility.Ineligible);
        using var service = new CenteringService(unused, unused, unused, unused, settings);
        service.RecordAttempt(false, TimeSpan.FromMilliseconds(2));
        Assert.Equal(default, service.GetStats().LastCenteringTime);
        service.RecordAttempt(true, TimeSpan.FromMilliseconds(3));
        var success = service.GetStats().LastCenteringTime;
        Assert.Equal(DateTimeKind.Utc, success.Kind);
        service.RecordAttempt(false, TimeSpan.FromMilliseconds(5));
        Assert.Equal(success, service.GetStats().LastCenteringTime);
        Assert.Equal(3, service.GetStats().TotalCenteringAttempts);
    }

    [Theory]
    [InlineData(CenteringEligibility.Excluded, 1)]
    [InlineData(CenteringEligibility.Ineligible, 0)]
    public void DeliberateSkips_DoNotBecomeFailedPlacementsOrActivity(CenteringEligibility reason, int expectedSkips)
    {
        var path = _dir.File("statistics.json");
        using var settings = new SettingsService(_dir.File("settings.json"));
        var unused = new ThrowingNativeServices("Rejected targets must not reach native mechanics.", reason);
        using var service = new CenteringService(unused, unused, unused, unused, settings,
            statsStore: new StatisticsStore(statsPath: path));
        Assert.False(service.CenterWindow(new IntPtr(123), isManual: true));
        var stats = service.GetStats();
        Assert.Equal(expectedSkips, stats.SkippedDueToExclusions);
        Assert.Equal(0, stats.TotalCenteringAttempts);
        Assert.Equal(0, stats.FailedCenterings);
        Assert.Empty(stats.CenteringEvents);
        Assert.Equal(default, stats.LastCenteringTime);
        service.Dispose();
        Assert.Equal(expectedSkips, new StatisticsStore(statsPath: path).LoadStats().SkippedDueToExclusions);
    }

    public void Dispose() => _dir.Dispose();
}
