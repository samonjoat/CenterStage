using System.Drawing;
using System.IO;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class StatisticsConcurrencyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    private string StatsPath => Path.Combine(_directory, "statistics.json");

    private CenteringService CreateService()
    {
        var unused = new UnusedNativeServices();
        return new CenteringService(unused, unused, unused, unused,
            new SettingsService(Path.Combine(_directory, "settings.json")),
            statsStore: new StatisticsStore(statsPath: StatsPath));
    }

    [Fact]
    public void ConcurrentAttemptsAndReads_KeepExactCounts_AndResetIsDurable()
    {
        using var service = CreateService();
        service.StatisticsChanged += (_, _) => throw new InvalidOperationException("broken observer");
        Parallel.For(0, 100, index =>
        {
            service.RecordAttempt(index % 2 == 0, TimeSpan.FromMilliseconds(10), index % 3 == 0, "chrome.exe");
            var snapshot = service.GetStats();
            Assert.Equal(snapshot.TotalCenteringAttempts, snapshot.SuccessfulCenterings + snapshot.FailedCenterings);
        });

        var stats = service.GetStats();
        Assert.Equal(100, stats.TotalCenteringAttempts);
        Assert.Equal(50, stats.SuccessfulCenterings);
        Assert.Equal(50, stats.FailedCenterings);
        Assert.Equal(17, stats.ManualCenteredWindows);
        Assert.Equal(33, stats.AutoCenteredWindows);
        Assert.Equal(50, stats.ApplicationCounts["chrome.exe"]);
        Assert.Equal(100, stats.CenteringEvents.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(10), stats.AverageResponseTime);
        stats.CenteringEvents[0].ProcessName = "external mutation";
        Assert.DoesNotContain(service.GetStats().CenteringEvents, item => item.ProcessName == "external mutation");

        service.ResetStats();
        var persisted = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Equal(0, persisted.TotalCenteringAttempts);
        Assert.Empty(persisted.CenteringEvents);
        service.RecordAttempt(true, TimeSpan.FromMilliseconds(3), true, "new.exe");
        service.Dispose();
        persisted = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Equal(1, persisted.TotalCenteringAttempts);
        Assert.Equal("new.exe", Assert.Single(persisted.CenteringEvents).ProcessName);
    }

    [Fact]
    public void ResetFailure_IsReported_InsteadOfClaimingPersistenceSucceeded()
    {
        new StatisticsStore(statsPath: StatsPath).SaveStats(new CenteringStatistics { TotalCenteringAttempts = 10 });
        using var service = CreateService();
        var before = File.ReadAllText(StatsPath);
        using (var blocker = new FileStream(StatsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(service.ResetStats);
            Assert.NotNull(service.GetStats().PersistenceError);
        }
        Assert.Equal(before, File.ReadAllText(StatsPath));
    }

    private sealed class UnusedNativeServices : IWindowBoundsService, IMonitorService, IWindowStateService, INotificationService
    {
        private static Exception Unexpected() => new InvalidOperationException("Statistics tests must not access live windows");
        public Rectangle GetWindowBounds(IntPtr handle) => throw Unexpected();
        public WindowFrameBounds? GetWindowFrameBounds(IntPtr handle) => throw Unexpected();
        public MonitorInfo? GetMonitorFromWindow(IntPtr handle) => throw Unexpected();
        public IEnumerable<MonitorInfo> GetAllMonitors() => throw Unexpected();
        public MonitorInfo GetPrimaryMonitor() => throw Unexpected();
        public WindowState GetWindowState(IntPtr handle) => throw Unexpected();
        public bool CanCenterWindow(IntPtr handle, bool isManual = false) => throw Unexpected();
        public bool IsFullscreen(IntPtr handle) => throw Unexpected();
        public bool NotificationsEnabled { get; set; }
        public void ShowCenteringSucceededNotification(string process, bool manual) => throw Unexpected();
        public void ShowCenteringFailedNotification(string process, string reason) => throw Unexpected();
        public void ShowApplicationStateNotification(bool starting) => throw Unexpected();
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
