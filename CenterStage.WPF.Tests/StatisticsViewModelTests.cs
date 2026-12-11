using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class StatisticsViewModelTests
{
    [Fact]
    public Task LastCenteringUsesLocalDatesAcrossMidnightAndReset() => WpfTestThread.Run(() =>
    {
        var clock = new Clock { Now = new DateTimeOffset(2026, 1, 2, 22, 50, 0, TimeSpan.Zero) };
        var local = new DateTime(2026, 1, 2, 23, 45, 0);
        using var model = new StatisticsViewModel(new CenteringStatistics
        {
            LastCenteringTime = new DateTime(2026, 1, 2, 22, 45, 0, DateTimeKind.Utc)
        }, clock);
        Assert.Equal(local.ToString("h:mm tt"), model.LastCentering);
        Assert.Equal(local.ToString("MMM d, yyyy, h:mm tt"), model.LastCenteringTooltip);

        clock.Now = clock.Now.AddMinutes(15); // Midnight in the fixture zone, still January 2 in UTC.
        model.RefreshCalendar();
        Assert.Equal(local.ToString("MMM d, h:mm tt"), model.LastCentering);
        Assert.Equal(local.ToString("MMM d, yyyy, h:mm tt"), model.LastCenteringTooltip);

        clock.Now = clock.Now.AddYears(1);
        model.RefreshCalendar();
        Assert.Equal(local.ToString("MMM d, yyyy"), model.LastCentering);
        Assert.Equal(local.ToString("MMM d, yyyy, h:mm tt"), model.LastCenteringTooltip);

        model.UpdateStats(new CenteringStatistics());
        Assert.Equal("Never", model.LastCentering);
        Assert.Equal("No windows centered yet.", model.LastCenteringTooltip);
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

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

    [Fact]
    public Task TopApplications_RefreshesRankAndCutoff() => WpfTestThread.Run(() =>
    {
        var stats = new CenteringStatistics();
        for (var i = 1; i <= 11; i++) stats.ApplicationCounts[$"app{i}.exe"] = i;
        using var model = new StatisticsViewModel(stats, new Clock());
        var initial = new[] { 11, 10, 9, 8, 7, 6, 5, 4, 3, 2 };
        Assert.Equal(initial.Select(i => ($"App{i}", i)), model.TopApplications.Select(app => (app.AppName, app.Count)));

        stats.ApplicationCounts["app1.exe"] = 12;
        model.UpdateStats(stats);
        var refreshed = new[] { ("App1", 12) }.Concat(initial.Take(9).Select(i => ($"App{i}", i)));
        Assert.Equal(refreshed, model.TopApplications.Select(app => (app.AppName, app.Count)));
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TopAppNamesCarryIntoExport() => WpfTestThread.Run(() =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["msedge.exe"] = 7;
        stats.ApplicationCounts["sample.exe"] = 3;
        using var model = new StatisticsViewModel(stats, new Clock());
        Assert.Equal(new[] { ("Microsoft Edge", 7), ("Sample", 3) },
            model.TopApplications.Select(app => (app.AppName, app.Count)));
        var rows = StatisticsExport.Format(model).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(new[] { CsvRow.Format("Microsoft Edge", "7"), CsvRow.Format("Sample", "3") },
            rows.SkipWhile(row => row != CsvRow.Format("App Name", "Count")).Skip(1));
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TopAppBarsRescaleAfterLeaderChanges() => WpfTestThread.Run(() =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["first.exe"] = 4;
        stats.ApplicationCounts["second.exe"] = 2;
        using var model = new StatisticsViewModel(stats, new Clock());
        var before = model.TopApplications.ToDictionary(app => app.AppName, app => app.ProgressPercentage);
        Assert.Equal(100d, before["First"]);
        Assert.Equal(50d, before["Second"]);

        stats.ApplicationCounts["second.exe"] = 8;
        model.UpdateStats(stats);
        var after = model.TopApplications.ToDictionary(app => app.AppName, app => app.ProgressPercentage);
        Assert.Equal(50d, after["First"]);
        Assert.Equal(100d, after["Second"]);
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task SameCounts_SameTopTen() => WpfTestThread.Run(() =>
    {
        string[] tied = ["a", "B", "c", "D", "e", "F", "g", "H", "i", "J", "k"];
        string[] expected = ["Winner", "A", "B", "C", "D", "E", "F", "G", "H", "I"];
        foreach (var names in new[] { tied, tied.Reverse().ToArray() })
        {
            var stats = new CenteringStatistics();
            foreach (var name in names) stats.ApplicationCounts[name + ".exe"] = 1;
            stats.ApplicationCounts["winner.exe"] = 2;
            using var model = new StatisticsViewModel(stats, new Clock());
            Assert.Equal(expected, model.TopApplications.Select(app => app.AppName));
            var rows = StatisticsExport.Format(model).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(expected.Select(name => CsvRow.Format(name, name == "Winner" ? "2" : "1")),
                rows.SkipWhile(row => row != CsvRow.Format("App Name", "Count")).Skip(1));
        }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task SuccessRateReflectsFirstAttempts() => WpfTestThread.Run(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            using var model = new StatisticsViewModel(new CenteringStatistics(), new Clock());
            Assert.Equal("0.0%", model.SuccessRate);
            model.UpdateStats(new CenteringStatistics { TotalCenteringAttempts = 3, SuccessfulCenterings = 2 });
            Assert.Equal("66.7%", model.SuccessRate);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task AverageTimeIncludesWholeSeconds() => WpfTestThread.Run(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var stats = new CenteringStatistics { AverageResponseTime = TimeSpan.FromMilliseconds(1250) };
            using var model = new StatisticsViewModel(stats, new Clock());
            Assert.Equal("1250.0ms", model.AverageTime);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task SelectingCurrentPeriodRetriesOnlyAfterFailure()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var clock = new Clock();
            var stats = new CenteringStatistics();
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
            var attempts = 0;
            using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, cancellation) =>
                ++attempts == 1 ? throw new InvalidOperationException("Fixture failure") :
                Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, cancellation)));
            await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.NotNull(model.TimelineError);

            model.SelectedTimePeriod = TimePeriod.Today;
            await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Null(model.TimelineError);
            Assert.Equal(1, model.TimelineData.Sum(point => point.Count));

            model.SelectedTimePeriod = TimePeriod.Today;
            await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(2, attempts);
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
