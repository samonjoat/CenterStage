using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.Models;

namespace CenterStage.WPF.Tests;

public sealed class TimelineAggregationTests
{
    [Fact]
    public void ActualBuckets_ProduceProportionalHeights_AndSingularPluralTooltips()
    {
        var start = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(Event(start));
        stats.CenteringEvents.Add(Event(start.AddHours(1)));
        stats.CenteringEvents.Add(Event(start.AddHours(1).AddMinutes(1)));
        var points = TimelineAggregation.Build(stats, TimePeriod.Today, start.AddHours(3), TimeZoneInfo.Utc, TestContext.Current.CancellationToken);
        Assert.Equal(75, points[0].BarHeight); Assert.Equal(150, points[1].BarHeight); Assert.Equal(0, points[2].BarHeight);
        Assert.EndsWith("\n1 centering", points[0].TooltipText);
        Assert.EndsWith("\n2 centerings", points[1].TooltipText);
        Assert.EndsWith("\n0 centerings", points[2].TooltipText);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-8)]
    [InlineData(5.5)]
    public void Today_CountsSuccessfulLocalDayEventsAcrossUtcDateBoundaries(double offset)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("fixture", TimeSpan.FromHours(offset), "fixture", "fixture");
        var day = new DateTimeOffset(2026, 1, 2, 0, 0, 0, zone.BaseUtcOffset);
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(Event(day.AddTicks(-1)));
        stats.CenteringEvents.Add(Event(day));
        stats.CenteringEvents.Add(Event(day.AddMinutes(10), success: false));
        stats.CenteringEvents.Add(Event(day.AddHours(23).AddMinutes(59)));
        stats.CenteringEvents.Add(Event(day.AddDays(1)));
        var points = TimelineAggregation.Build(stats, TimePeriod.Today, day.AddDays(1).AddTicks(-1), zone, TestContext.Current.CancellationToken);
        Assert.Equal(24, points.Count);
        Assert.Equal(2, points.Sum(point => point.Count));
        Assert.Equal(1, points[0].Count);
        Assert.Equal(1, points[23].Count);
        Assert.Contains("local", points[23].TooltipText);
    }

    [Theory]
    [InlineData(TimePeriod.Week, 7)]
    [InlineData(TimePeriod.Month, 30)]
    public void CalendarRanges_IncludeTheirFirstDay_AndExcludeOlderAndFutureEvents(TimePeriod period, int days)
    {
        var now = new DateTimeOffset(2026, 2, 1, 12, 0, 0, TimeSpan.Zero);
        var start = now.Date.AddDays(1 - days);
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(Event(new DateTimeOffset(start, TimeSpan.Zero)));
        stats.CenteringEvents.Add(Event(new DateTimeOffset(start.AddTicks(-1), TimeSpan.Zero)));
        stats.CenteringEvents.Add(Event(now.AddSeconds(1)));
        stats.CenteringEvents.Add(Event(now));
        var points = TimelineAggregation.Build(stats, period, now, TimeZoneInfo.Utc, TestContext.Current.CancellationToken);
        Assert.Equal(days, points.Count);
        Assert.Equal(2, points.Sum(point => point.Count));
        Assert.Equal(1, points[0].Count);
        Assert.Equal(1, points[^1].Count);
    }

    [Theory]
    [InlineData(3, 8, 7, 30, 3)] // Spring: 02:00 does not exist.
    [InlineData(11, 1, 5, 30, 1)] // Fall: both UTC instants map to 01:30.
    public void DaylightSaving_UsesLocalCalendarHoursWithoutLosingRepeatedInstants(int month, int day, int hour, int minute, int bucket)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var first = new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.Zero);
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(Event(first));
        if (month == 11) stats.CenteringEvents.Add(Event(first.AddHours(1)));
        var points = TimelineAggregation.Build(stats, TimePeriod.Today, first.AddHours(5), zone, TestContext.Current.CancellationToken);
        Assert.Equal(month == 11 ? 2 : 1, points[bucket].Count);
        Assert.Equal(0, points[2].Count);
        Assert.Equal(month == 11 ? 2 : 1, points.Sum(point => point.Count));
    }

    private static CenteringEvent Event(DateTimeOffset time, bool success = true) =>
        new() { Timestamp = time.UtcDateTime, WasSuccessful = success };
}
