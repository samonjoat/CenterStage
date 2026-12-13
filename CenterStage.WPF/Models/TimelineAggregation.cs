using CenterStage.Core;

namespace CenterStage.WPF.Models;

internal static class StatisticsTime
{
    internal static string Format(DateTime time, bool hourOnly = false)
    {
        var format = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat;
        if (string.IsNullOrWhiteSpace(format.AMDesignator) || string.IsNullOrWhiteSpace(format.PMDesignator) ||
            format.AMDesignator == format.PMDesignator)
            return time.ToString("HH:mm");
        return time.ToString(hourOnly ? "h tt" : "h:mm tt");
    }
}

internal static class TimelineAggregation
{
    /// <summary>Local calendar buckets; repeated DST hours combine, missing hours remain zero.</summary>
    public static List<TimelineDataPoint> Build(CenteringStatistics snapshot, TimePeriod period,
        DateTimeOffset now, TimeZoneInfo zone, CancellationToken cancellation = default)
    {
        if (!Enum.IsDefined(period)) throw new ArgumentOutOfRangeException(nameof(period));
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var days = period == TimePeriod.Week ? 7 : period == TimePeriod.Month ? 30 : 1;
        var start = today.AddDays(1 - days);
        var counts = new int[period == TimePeriod.Today ? 24 : days];
        foreach (var item in snapshot.CenteringEvents)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!item.WasSuccessful || item.UtcTimestamp > now.UtcDateTime) continue;
            var local = TimeZoneInfo.ConvertTimeFromUtc(item.UtcTimestamp, zone);
            if (local.Date < start || local.Date > today) continue;
            var index = period == TimePeriod.Today ? local.Hour : (local.Date - start).Days;
            counts[index]++;
        }
        var maximum = counts.Max();
        return counts.Select((count, index) =>
        {
            var time = period == TimePeriod.Today ? start.AddHours(index) : start.AddDays(index);
            var label = time.ToString(period == TimePeriod.Today ? "HH:mm" : "MMM d");
            var bucketLabel = period == TimePeriod.Today ? $"{time:MMM d}, {StatisticsTime.Format(time, hourOnly: true)}" : time.ToString("MMM d, yyyy");
            return new TimelineDataPoint
            {
                Time = time, Count = count, Label = label,
                BarHeight = maximum == 0 ? 0 : count * 150.0 / maximum,
                TooltipText = $"{bucketLabel} (local)\n{count} centering{(count == 1 ? "" : "s")}"
            };
        }).ToList();
    }
}
