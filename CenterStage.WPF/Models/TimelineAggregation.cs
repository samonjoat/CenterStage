using CenterStage.Core;

namespace CenterStage.WPF.Models;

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
            var label = period switch
            {
                TimePeriod.Today => time.Hour % 6 == 0 ? time.Hour.ToString() : " ",
                TimePeriod.Week => time.ToString("ddd"),
                _ => time.Day % 5 == 0 || time.Day == 1 ? time.Day.ToString() : " "
            };
            var bucketLabel = period == TimePeriod.Today ? time.ToString("MMM d, h tt") : time.ToString("MMM d, yyyy");
            return new TimelineDataPoint
            {
                Time = time, Count = count, Label = label,
                BarHeight = maximum == 0 ? 0 : count * 150.0 / maximum,
                TooltipText = $"{bucketLabel} (local)\n{count} centering{(count == 1 ? "" : "s")}"
            };
        }).ToList();
    }
}
