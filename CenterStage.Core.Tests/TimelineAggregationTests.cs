using CenterStage.Core.Models;

namespace CenterStage.Core.Tests;

/// <summary>Exercises the real statistics range API; chart aggregation lives and is tested in WPF.</summary>
public sealed class TimelineAggregationTests
{
    [Theory]
    [InlineData(1)] [InlineData(7)] [InlineData(30)]
    public void Range_ReturnsChronologicallySortedInstants_WithinRequestedCalendarSpan(int days)
    {
        var start = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.FromHours(5.5));
        var end = start.AddDays(days);
        var stats = new CenteringStatistics();
        foreach (var stamp in new[] { end.AddTicks(-1), end, start.AddTicks(-1), start.AddHours(1), start })
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = stamp.UtcDateTime });
        Assert.Equal(new[] { start.UtcDateTime, start.AddHours(1).UtcDateTime, end.AddTicks(-1).UtcDateTime },
            stats.GetEventsByTimeRange(start, end).Select(item => item.Timestamp));
        Assert.Equal(5, stats.CenteringEvents.Count); // Query does not mutate retained history.
    }

    [Fact]
    public void EmptyOrZeroRange_IsEmpty_AndReverseRangeIsRejected()
    {
        var start = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var stats = new CenteringStatistics();
        Assert.Empty(stats.GetEventsByTimeRange(start, start.AddDays(1)));
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = start.UtcDateTime });
        Assert.Empty(stats.GetEventsByTimeRange(start, start));
        Assert.Throws<ArgumentException>(() => stats.GetEventsByTimeRange(start, start.AddTicks(-1)));
    }

    [Fact]
    public void DateTimeUtcOverload_PreservesTheSameHalfOpenInstants()
    {
        var start = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var stats = new CenteringStatistics();
        foreach (var stamp in new[] { start.AddTicks(-1), start, start.AddDays(1) })
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = stamp });
        Assert.Equal(start, Assert.Single(stats.GetEventsByTimeRange(start, start.AddDays(1))).Timestamp);
    }
}