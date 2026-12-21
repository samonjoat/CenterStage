using System.IO;
using CenterStage.Core;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class StatisticsExportTests
{
    [Fact]
    public Task AverageTimeExportsWithDecimalComma() => WpfTestThread.Run(() =>
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            using var report = new StatisticsViewModel(new CenteringStatistics
            {
                AverageResponseTime = TimeSpan.FromMilliseconds(42.5)
            });
            var row = Assert.Single(StatisticsExport.Format(report).Split(Environment.NewLine),
                line => line.StartsWith("\"Average Time\",", StringComparison.Ordinal));
            Assert.Equal("\"Average Time\",\"42,5 ms\"", row);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task PartialHistoryExportWarnsWithoutIncludingPrivateErrorDetails() => WpfTestThread.Run(() =>
    {
        var stats = new CenteringStatistics
        {
            TotalCenteringAttempts = 2, SuccessfulCenterings = 2,
            ApplicationCounts = { ["notepad.exe"] = 2 },
            PersistenceError = "History unreadable: private-folder-name"
        };
        using var report = new StatisticsViewModel(stats);
        var csv = StatisticsExport.Format(report);
        Assert.Contains("\"Warning\",\"Saved history may be incomplete.\"", csv);
        Assert.DoesNotContain("private-folder-name", csv);
        Assert.Contains("\"Windows Centered\",\"2\"", csv);
        Assert.Contains("\"Notepad\",\"2\"", csv);

        stats.PersistenceError = null;
        report.UpdateStats(stats);
        Assert.DoesNotContain("Warning", StatisticsExport.Format(report));
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task SavedLastCenteringSurvivesExportWithoutCounters() => WpfTestThread.Run(() =>
    {
        using var report = new StatisticsViewModel(new CenteringStatistics
        {
            LastCenteringTime = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc)
        });
        var csv = StatisticsExport.Format(report);
        Assert.Contains("\"Last Centering (UTC)\",\"2026-01-02T12:00:00.0000000Z\"", csv);
        Assert.Contains("\"Windows Centered\",\"0\"", csv);

        report.UpdateStats(new CenteringStatistics());
        Assert.DoesNotContain("Last Centering", StatisticsExport.Format(report));
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ExclusionOnlyHistoryIsDistinctFromAnEmptyExport() => WpfTestThread.Run(() =>
    {
        using var report = new StatisticsViewModel(new CenteringStatistics { SkippedDueToExclusions = 3 });
        var csv = StatisticsExport.Format(report);
        Assert.Contains("\"Skipped Due to Exclusions\",\"3\"", csv);
        Assert.Contains("\"Centering Attempts\",\"0\"", csv);
        Assert.Contains("\"Failed Centerings\",\"0\"", csv);
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task StatisticsExport_MatchesDisplayedMetricsAndApplications() => WpfTestThread.Run(() =>
    {
        using var report = new StatisticsViewModel(new CenteringStatistics
        {
            // Older totals need not be fully attributed to either mode.
            SuccessfulCenterings = 9, ManualCenteredWindows = 3, AutoCenteredWindows = 4, TotalCenteringAttempts = 12,
            FailedCenterings = 2,
            AverageResponseTime = TimeSpan.FromMilliseconds(42.5),
            ApplicationCounts = { ["notepad.exe"] = 2, ["editor, pro.exe"] = 7 }
        });
        Assert.Equal("3 / 4", report.ManualAutoSummary);
        using var rows = new StringReader(StatisticsExport.Format(report));
        Assert.Equal("\"Metric\",\"Value\"", rows.ReadLine());
        Assert.Equal("\"Windows Centered\",\"9\"", rows.ReadLine());
        Assert.Equal("\"Manual Centerings\",\"3\"", rows.ReadLine());
        Assert.Equal($"\"Success Rate\",\"{report.SuccessRate}\"", rows.ReadLine());
        Assert.Equal($"\"Average Time\",\"{report.AverageTime}\"", rows.ReadLine());
        Assert.Equal("\"Automatic Centerings\",\"4\"", rows.ReadLine());
        Assert.Contains("(2 failed)", report.SuccessTooltip);
        Assert.Equal("\"Failed Centerings\",\"2\"", rows.ReadLine());
        // The success rate uses all 12 attempts, not just the 9 successes and 2 failures.
        Assert.Equal("\"Centering Attempts\",\"12\"", rows.ReadLine());
        Assert.Equal("\"Skipped Due to Exclusions\",\"0\"", rows.ReadLine());
        Assert.Equal(string.Empty, rows.ReadLine());
        Assert.Equal("\"Top Applications\"", rows.ReadLine());
        Assert.Equal("\"App Name\",\"Count\"", rows.ReadLine());
        Assert.Equal("\"Editor, pro\",\"7\"", rows.ReadLine());
        Assert.Equal("\"Notepad\",\"2\"", rows.ReadLine());
        Assert.Null(rows.ReadLine());
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);
}
