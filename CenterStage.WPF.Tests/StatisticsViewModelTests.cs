using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using static CenterStage.WPF.Tests.WpfTestHost;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class StatisticsViewModelTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static FakeClock FixtureClock() => new() { Zone = TimeZoneInfo.CreateCustomTimeZone("fixture", TimeSpan.FromHours(1), "fixture", "fixture") };

    [Fact]
    public Task LastCenteringOutsideTheSelectedCalendarStillShowsLocalDateAndTime() => RunAsync(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var culture = new System.Globalization.CultureInfo("ar-SA", false);
            culture.DateTimeFormat.Calendar = new System.Globalization.UmAlQuraCalendar();
            System.Globalization.CultureInfo.CurrentCulture = culture;
            var clock = FixtureClock();
            clock.Now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
            using var model = new StatisticsViewModel(new CenteringStatistics
            {
                LastCenteringTime = new DateTime(1601, 1, 1, 23, 30, 0, DateTimeKind.Utc)
            }, clock);

            Assert.Equal("1601-01-02", model.LastCentering);
            Assert.Equal("1601-01-02, 00:30", model.LastCenteringTooltip);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    });

    [Fact]
    public Task LastCenteringShowsTheYearAcrossALocalCalendarNewYear() => RunAsync(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var culture = new System.Globalization.CultureInfo("ar-SA", false);
            culture.DateTimeFormat.Calendar = new System.Globalization.UmAlQuraCalendar();
            System.Globalization.CultureInfo.CurrentCulture = culture;
            var clock = FixtureClock();
            clock.Now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
            var last = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            using var model = new StatisticsViewModel(new CenteringStatistics { LastCenteringTime = last }, clock);

            // January and December 2026 fall in 1447 and 1448 respectively.
            Assert.Equal(last.AddHours(1).ToString("MMM d, yyyy", culture), model.LastCentering);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    });

    [Fact]
    public Task AfternoonTimesStayDistinctWithoutAmPmMarkers() => RunAsync(async token =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        var culture = new System.Globalization.CultureInfo("en-US", false);
        culture.DateTimeFormat.AMDesignator = culture.DateTimeFormat.PMDesignator = string.Empty;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
            var clock = FixtureClock();
            clock.Now = new DateTimeOffset(2026, 1, 2, 12, 45, 0, TimeSpan.Zero);
            using var model = new StatisticsViewModel(new CenteringStatistics
            {
                LastCenteringTime = clock.Now.UtcDateTime
            }, clock);
            Assert.Equal("13:45", model.LastCentering);
            Assert.Equal("Jan 2, 2026, 13:45", model.LastCenteringTooltip);
            await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
            Assert.StartsWith("Jan 2, 01:00 (local)", model.TimelineData[1].TooltipText);
            Assert.StartsWith("Jan 2, 13:00 (local)", model.TimelineData[13].TooltipText);
            clock.Now = clock.Now.AddDays(1);
            Assert.Equal("Jan 2, 13:45", model.LastCentering);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    });

    [Fact]
    public Task LastCenteringIsUnknownUntilEveryAttemptIsAccountedFor() => RunAsync(() =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics
        {
            TotalCenteringAttempts = 2, FailedCenterings = 1
        }, FixtureClock());

        Assert.Equal("Unknown", model.LastCentering);
        Assert.Equal("Last centering time unavailable.", model.LastCenteringTooltip);

        model.UpdateStats(new CenteringStatistics { TotalCenteringAttempts = 2, FailedCenterings = 2 });
        Assert.Equal("Never", model.LastCentering);
        Assert.Equal("No windows centered yet.", model.LastCenteringTooltip);
    });

    [Fact]
    public Task MissingTimestampDoesNotDenySuccessfulCenterings() => RunAsync(() =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics
        {
            TotalCenteringAttempts = 1, SuccessfulCenterings = 1
        }, FixtureClock());

        Assert.Equal("Unknown", model.LastCentering);
        Assert.Equal("Last centering time unavailable.", model.LastCenteringTooltip);

        model.UpdateStats(new CenteringStatistics { PersistenceError = "History unreadable" });
        Assert.Equal("Unknown", model.LastCentering);
        Assert.Equal("Last centering time unavailable.", model.LastCenteringTooltip);

        model.UpdateStats(new CenteringStatistics { TotalCenteringAttempts = 1, FailedCenterings = 1 });
        Assert.Equal("Never", model.LastCentering);
        Assert.Equal("No windows centered yet.", model.LastCenteringTooltip);
    });

    [Fact]
    public Task LastCenteringUsesLocalDatesAcrossMidnightAndReset() => RunAsync(() =>
    {
        var clock = FixtureClock(); clock.Now = new DateTimeOffset(2026, 1, 2, 22, 50, 0, TimeSpan.Zero);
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
    });

    [Fact]
    public Task ActualViewModel_UsesOwnedSnapshots_LocalTime_AndLatestSelectedPeriod() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics { ManualCenteredWindows = 1, SuccessfulCenterings = 2,
            LastCenteringTime = new DateTime(2026, 1, 2, 0, 30, 0, DateTimeKind.Utc) };
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-2), WasSuccessful = true });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-1), WasSuccessful = true });
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-1), WasSuccessful = false });
        using var model = new StatisticsViewModel(stats, clock);
        stats.ManualCenteredWindows = 99;
        Assert.Equal(1, model.ManualCenterings);
        Assert.Equal(new DateTime(2026, 1, 2, 1, 30, 0).ToString("h:mm tt"), model.LastCentering);
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        Assert.Equal(24, model.TimelineData.Count);
        Assert.Equal(2, model.TimelineData.Sum(point => point.Count));
        Assert.Equal(1, model.ChartMaximum);
        model.SelectedTimePeriod = TimePeriod.Week;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Equal(7, model.TimelineData.Count);
        Assert.Equal(2, model.TimelineData.Sum(point => point.Count));
        var updated = stats.Clone();
        updated.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddMinutes(-1), WasSuccessful = true });
        model.UpdateStats(updated);
        updated.CenteringEvents.Clear();
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Equal(3, model.TimelineData.Sum(point => point.Count));
        model.Dispose();
        await model.LoadTimelineDataAsync(TimePeriod.Month);
        Assert.Equal(7, model.TimelineData.Count);
    });

    [Fact]
    public Task CalendarRefresh_RebucketsAfterMidnightAndZoneChangeWithoutNewCenteringEvents() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.GetUtcNow().UtcDateTime.AddHours(-1), WasSuccessful = true });
        using var model = new StatisticsViewModel(stats, clock);
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        Assert.Equal(1, model.TimelineData.Sum(point => point.Count));
        clock.Now = clock.Now.AddDays(1);
        model.RefreshCalendar();
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Equal(0, model.TimelineData.Sum(point => point.Count));
        Assert.Equal(new DateTime(2026, 1, 3), model.TimelineData[0].Time);
        clock.Zone = TimeZoneInfo.CreateCustomTimeZone("next-date", TimeSpan.FromHours(12), "next-date", "next-date");
        model.RefreshCalendar();
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Equal(new DateTime(2026, 1, 4), model.TimelineData[0].Time);
    });

    [Fact]
    public Task TopApplications_RefreshesRankAndCutoff() => RunAsync(() =>
    {
        var stats = new CenteringStatistics();
        for (var i = 1; i <= 11; i++) stats.ApplicationCounts[$"app{i}.exe"] = i;
        using var model = new StatisticsViewModel(stats, FixtureClock());
        var initial = new[] { 11L, 10, 9, 8, 7, 6, 5, 4, 3, 2 };
        Assert.Equal(initial.Select(i => ($"App{i}", i)), model.TopApplications.Select(app => (app.AppName, app.Count)));

        stats.ApplicationCounts["app1.exe"] = 12;
        model.UpdateStats(stats);
        var refreshed = new[] { ("App1", 12L) }.Concat(initial.Take(9).Select(i => ($"App{i}", i)));
        Assert.Equal(refreshed, model.TopApplications.Select(app => (app.AppName, app.Count)));
    });

    [Fact]
    public Task ExecutableCasingDoesNotSplitCountsBeforeRankingOrExport() => RunAsync(() =>
    {
        var stats = new CenteringStatistics
        {
            ApplicationCounts = { ["MSedge.exe"] = 3, ["msedge.exe"] = 5 }
        };
        for (var i = 1; i <= 10; i++) stats.ApplicationCounts[$"editor{i}.exe"] = 6;
        using var model = new StatisticsViewModel(stats, FixtureClock());
        var apps = model.TopApplications;
        Assert.Equal("Microsoft Edge", apps[0].AppName);
        Assert.Equal(8, apps[0].Count);
        Assert.Equal(75d, apps[1].ProgressPercentage);
        Assert.Equal(10, apps.Count);
        Assert.Contains(CsvRow.Format("Microsoft Edge", "8"), StatisticsExport.Format(model));
    });

    [Fact]
    public Task SharedNamesKeepTheRecordedProcessExtensionsInStatisticsAndExport() => RunAsync(() =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics
        {
            ApplicationCounts = { ["tool.com"] = 7, ["tool.exe"] = 4 }
        }, FixtureClock());
        Assert.Equal(new[] { "tool.com", "tool.exe" }, model.TopApplications.Select(app => app.AppName));
        Assert.Equal("tool.com", model.TopApplications[0].Executable);
        var csv = StatisticsExport.Format(model);
        Assert.Contains(CsvRow.Format("tool.com", "7"), csv);
        Assert.Contains(CsvRow.Format("tool.exe", "4"), csv);
    });

    [Fact]
    public Task TopAppsWithMatchingDisplayNamesStayDistinctInStatisticsAndExport() => RunAsync(() =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics
        {
            ApplicationCounts = { ["powershell.exe"] = 7, ["pwsh.exe"] = 4, ["msedge.exe"] = 2 }
        }, FixtureClock());
        Assert.Equal(new[] { ("powershell.exe", 7L), ("pwsh.exe", 4L), ("Microsoft Edge", 2L) },
            model.TopApplications.Select(app => (app.AppName, app.Count)));
        var csv = StatisticsExport.Format(model);
        Assert.Contains(CsvRow.Format("powershell.exe", "7"), csv);
        Assert.Contains(CsvRow.Format("pwsh.exe", "4"), csv);
    });

    [Fact]
    public Task MatchingNamesRemainDistinctWhenOnlyOneFitsInTheTopTen() => RunAsync(() =>
    {
        var stats = new CenteringStatistics
        {
            ApplicationCounts = { ["powershell.exe"] = 2, ["pwsh.exe"] = 1 }
        };
        for (var i = 1; i <= 9; i++) stats.ApplicationCounts[$"editor{i}.exe"] = 5;
        using var model = new StatisticsViewModel(stats, FixtureClock());
        Assert.Equal("powershell.exe", model.TopApplications[9].AppName);
        Assert.Contains(CsvRow.Format("powershell.exe", "2"), StatisticsExport.Format(model));

        stats.ApplicationCounts["pwsh.exe"] = 3;
        model.UpdateStats(stats);
        Assert.Equal("pwsh.exe", model.TopApplications[9].AppName);
        var csv = StatisticsExport.Format(model);
        Assert.Contains(CsvRow.Format("pwsh.exe", "3"), csv);
        Assert.DoesNotContain("powershell.exe", csv);
    });

    [Fact]
    public Task TopAppNamesCarryIntoExport() => RunAsync(() =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["msedge.exe"] = 7;
        stats.ApplicationCounts["sample.exe"] = 3;
        using var model = new StatisticsViewModel(stats, FixtureClock());
        Assert.Equal(new[] { ("Microsoft Edge", 7L), ("Sample", 3L) },
            model.TopApplications.Select(app => (app.AppName, app.Count)));
        var rows = StatisticsExport.Format(model).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(new[] { CsvRow.Format("Microsoft Edge", "7"), CsvRow.Format("Sample", "3") },
            rows.SkipWhile(row => row != CsvRow.Format("App Name", "Count")).Skip(1));
    });

    [Fact]
    public Task TopAppBarsRescaleAfterLeaderChanges() => RunAsync(() =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["first.exe"] = 4;
        stats.ApplicationCounts["second.exe"] = 2;
        using var model = new StatisticsViewModel(stats, FixtureClock());
        var before = model.TopApplications.ToDictionary(app => app.AppName, app => app.ProgressPercentage);
        Assert.Equal(100d, before["First"]);
        Assert.Equal(50d, before["Second"]);

        stats.ApplicationCounts["second.exe"] = 8;
        model.UpdateStats(stats);
        var after = model.TopApplications.ToDictionary(app => app.AppName, app => app.ProgressPercentage);
        Assert.Equal(50d, after["First"]);
        Assert.Equal(100d, after["Second"]);
    });

    [Fact]
    public Task SameCounts_SameTopTen() => RunAsync(() =>
    {
        string[] tied = ["a", "B", "c", "D", "e", "F", "g", "H", "i", "J", "k"];
        string[] expected = ["Winner", "A", "B", "C", "D", "E", "F", "G", "H", "I"];
        foreach (var names in new[] { tied, tied.Reverse().ToArray() })
        {
            var stats = new CenteringStatistics();
            foreach (var name in names) stats.ApplicationCounts[name + ".exe"] = 1;
            stats.ApplicationCounts["winner.exe"] = 2;
            using var model = new StatisticsViewModel(stats, FixtureClock());
            Assert.Equal(expected, model.TopApplications.Select(app => app.AppName));
            var rows = StatisticsExport.Format(model).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(expected.Select(name => CsvRow.Format(name, name == "Winner" ? "2" : "1")),
                rows.SkipWhile(row => row != CsvRow.Format("App Name", "Count")).Skip(1));
        }
    });

    [Fact]
    public Task SuccessRateReflectsFirstAttempts() => RunAsync(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            using var model = new StatisticsViewModel(new CenteringStatistics(), FixtureClock());
            Assert.Equal("0.0%", model.SuccessRate);
            model.UpdateStats(new CenteringStatistics { TotalCenteringAttempts = 3, SuccessfulCenterings = 2 });
            Assert.Equal("66.7%", model.SuccessRate);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    });

    [Fact]
    public Task AverageTimeIncludesWholeSeconds() => RunAsync(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var stats = new CenteringStatistics { AverageResponseTime = TimeSpan.FromMilliseconds(1250) };
            using var model = new StatisticsViewModel(stats, FixtureClock());
            Assert.Equal("1250.0 ms", model.AverageTime);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    });

    [Fact]
    public Task RecoveredHistoryDoesNotShowTheUnreadableReportsZeroActivity() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        using var model = new StatisticsViewModel(new CenteringStatistics { PersistenceError = "History unreadable" }, clock);
        await model.LoadTimelineDataAsync(TimePeriod.Week).WaitAsync(Timeout, token);
        Assert.False(model.CanShowMetrics);

        var recovered = new CenteringStatistics { TotalCenteringAttempts = 1, SuccessfulCenterings = 1 };
        recovered.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        clock.AdvancePastThrottle();
        model.UpdateStats(recovered);
        Assert.True(model.CanShowMetrics);
        Assert.Equal("Loading activity…", model.ChartHelp);
        Assert.Empty(model.TimelineData);

        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Equal(7, model.TimelineData.Count);
        Assert.Equal("1 successful centerings (local time)", model.ChartHelp);
    });

    [Fact]
    public Task FailedSamePeriodUpdateRemovesStaleBarsUntilRetry() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        var attempts = 0;
        using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, cancellation) =>
            ++attempts == 2 ? throw new InvalidOperationException("Fixture failure") :
            Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, cancellation)));
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        Assert.Equal(1, model.TimelineData.Sum(point => point.Count));

        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        clock.AdvancePastThrottle();
        model.UpdateStats(stats);
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.NotNull(model.TimelineError);
        Assert.Equal(model.TimelineError, model.ChartHelp);
        Assert.Empty(model.TimelineData);
        Assert.Empty(model.AxisStart);

        model.SelectedTimePeriod = TimePeriod.Today;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Null(model.TimelineError);
        Assert.Equal(2, model.TimelineData.Sum(point => point.Count));
    });

    [Fact]
    public Task ResetRemovesOldActivityEvenIfTheNextChartRefreshFails() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        var attempts = 0;
        using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, cancellation) =>
            ++attempts == 2 ? throw new InvalidOperationException("Fixture failure") :
            Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, cancellation)));
        await model.LoadTimelineDataAsync(TimePeriod.Week).WaitAsync(Timeout, token);
        Assert.Equal(1, model.TimelineData.Sum(point => point.Count));

        model.UpdateStats(new CenteringStatistics { ResetId = Guid.NewGuid() });
        var countBeforeRefresh = model.TimelineData.Sum(point => point.Count);
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.NotNull(model.TimelineError);
        Assert.Empty(model.TimelineData);
        Assert.Equal(0, countBeforeRefresh);
        Assert.Equal("0 successful centerings (local time)", model.TimelineSummary);

        model.SelectedTimePeriod = TimePeriod.Week;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Null(model.TimelineError);
        Assert.Equal(7, model.TimelineData.Count);
        Assert.All(model.TimelineData, point => Assert.Equal(0, point.Count));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ChangedRangeNeverShowsOldBarsWhenRefreshFails(bool midnight) => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        var attempts = 0;
        using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, cancellation) =>
            ++attempts == 2 ? throw new InvalidOperationException("Fixture failure") :
            Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, cancellation)));
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        Assert.Equal(1, model.TimelineData.Sum(point => point.Count));

        if (midnight)
        {
            clock.Now = clock.Now.AddDays(1);
            model.RefreshCalendar();
        }
        else model.SelectedTimePeriod = TimePeriod.Week;
        var oldBars = model.TimelineData.Count;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.NotNull(model.TimelineError);
        Assert.Empty(model.TimelineData);
        Assert.Equal(0, oldBars);
        Assert.Empty(model.AxisStart);

        model.SelectedTimePeriod = midnight ? TimePeriod.Today : TimePeriod.Week;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Null(model.TimelineError);
        Assert.Equal(midnight ? 24 : 7, model.TimelineData.Count);
        Assert.Equal(midnight ? 0 : 1, model.TimelineData.Sum(point => point.Count));
    });

    [Fact]
    public Task ChartHelpDistinguishesLoadingFromAConfirmedZero() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime.AddDays(-1), WasSuccessful = true });
        using var model = new StatisticsViewModel(stats, clock);
        var today = model.LoadTimelineDataAsync(TimePeriod.Today);
        Assert.Equal("Loading activity…", model.ChartHelp);
        await today.WaitAsync(Timeout, token);
        Assert.Equal("0 successful centerings (local time)", model.ChartHelp);

        var week = model.LoadTimelineDataAsync(TimePeriod.Week);
        Assert.Equal("Loading activity…", model.ChartHelp);
        await week.WaitAsync(Timeout, token);
        Assert.Equal("1 successful centerings (local time)", model.ChartHelp);
    });

    [Theory]
    [InlineData(TimePeriod.Today)]
    [InlineData(TimePeriod.Week)]
    public Task RetryingChartReplacesPreviousFailureWithLoading(TimePeriod retryPeriod) => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var attempts = 0;
        using var model = new StatisticsViewModel(new CenteringStatistics(), clock, (snapshot, period, now, zone, cancellation) =>
            ++attempts is 2 or 3 ? throw new InvalidOperationException("Fixture failure") :
            Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, cancellation)));
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        Assert.NotNull(model.TimelineError);

        model.SelectedTimePeriod = retryPeriod;
        Assert.Equal("Loading activity…", model.ChartHelp);
        Assert.Null(model.TimelineError);
        Assert.Empty(model.TimelineData);
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.NotNull(model.TimelineError);
        Assert.Equal(model.TimelineError, model.ChartHelp);

        model.SelectedTimePeriod = retryPeriod;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Null(model.TimelineError);
        Assert.Equal(retryPeriod == TimePeriod.Today ? 24 : 7, model.TimelineData.Count);
    });

    [Fact]
    public Task SelectingCurrentPeriodRetriesOnlyAfterFailure() => RunAsync(async token =>
    {
        var clock = FixtureClock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        var attempts = 0;
        using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, cancellation) =>
            ++attempts == 1 ? throw new InvalidOperationException("Fixture failure") :
            Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, cancellation)));
        await model.LoadTimelineDataAsync(TimePeriod.Today).WaitAsync(Timeout, token);
        Assert.NotNull(model.TimelineError);

        model.SelectedTimePeriod = TimePeriod.Today;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Null(model.TimelineError);
        Assert.Equal(1, model.TimelineData.Sum(point => point.Count));

        model.SelectedTimePeriod = TimePeriod.Today;
        await model.PendingTimelineUpdate.WaitAsync(Timeout, token);
        Assert.Equal(2, attempts);
    });
}
