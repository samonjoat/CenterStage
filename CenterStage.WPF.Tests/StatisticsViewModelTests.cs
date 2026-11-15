using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Tests;

public sealed class StatisticsViewModelTests
{
    [Fact]
    public Task ActualViewModel_UsesOwnedSnapshots_LocalTime_AndLatestSelectedPeriod()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var clock = new Clock();
            var stats = new CenteringStatistics { ManualCenteredWindows = 1, SuccessfulCenterings = 2,
                LastCenteringTime = new DateTime(2026, 1, 2, 0, 30, 0, DateTimeKind.Utc) };
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-2), WasSuccessful = true });
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-1), WasSuccessful = true });
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-1), WasSuccessful = false });
            using var model = new StatisticsViewModel(stats, clock);
            stats.ManualCenteredWindows = 99;
            Assert.Equal(1, model.ManualCenterings);
            Assert.Equal(new DateTime(2026, 1, 2, 1, 30, 0).ToString("h:mm tt"), model.LastCentering);
            await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(24, model.TimelineData.Count);
            Assert.Equal(2, model.TimelineData.Sum(point => point.Count));
            Assert.Equal(1, model.ChartMaximum);
            model.SelectedTimePeriod = TimePeriod.Week;
            await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(7, model.TimelineData.Count);
            Assert.Equal(2, model.TimelineData.Sum(point => point.Count));
            var updated = stats.Clone();
            updated.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddMinutes(-1), WasSuccessful = true });
            model.UpdateStats(updated);
            updated.CenteringEvents.Clear();
            await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(3, model.TimelineData.Sum(point => point.Count));
            model.Dispose();
            await model.LoadTimelineDataAsync(TimePeriod.Month);
            Assert.Equal(7, model.TimelineData.Count);
        }, token);
    }

    [Fact]
    public Task CalendarRefresh_RebucketsAfterMidnightAndZoneChangeWithoutNewCenteringEvents()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var clock = new Clock();
            var stats = new CenteringStatistics();
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-1), WasSuccessful = true });
            using var model = new StatisticsViewModel(stats, clock);
            await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(1, model.TimelineData.Sum(point => point.Count));
            clock.Now = clock.Now.AddDays(1);
            model.RefreshCalendar();
            await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(0, model.TimelineData.Sum(point => point.Count));
            Assert.Equal(new DateTime(2026, 1, 3), model.TimelineData[0].Time);
            clock.Zone = TimeZoneInfo.CreateCustomTimeZone("next-date", TimeSpan.FromHours(12), "next-date", "next-date");
            model.RefreshCalendar();
            await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(new DateTime(2026, 1, 4), model.TimelineData[0].Time);
        }, token);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("fixture", TimeSpan.FromHours(1), "fixture", "fixture");
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => Zone;
    }
}
