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
        Assert.Equal(10, service.GetStats().TotalCenteringAttempts);
        service.Dispose();
        Assert.Equal(before, File.ReadAllText(StatsPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reset_CannotRecoverPrivateHistory(bool recoveredFromBackup)
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        var old = new CenteringStatistics { TotalCenteringAttempts = 2 };
        old.ApplicationCounts.Add("private-fixture.exe", 2);
        store.SaveStats(old);
        store.SaveStats(old);
        if (recoveredFromBackup) File.WriteAllText(StatsPath, "{");
        using var service = CreateService();
        service.ResetStats();
        File.Delete(StatsPath);
        var after = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Equal(0, after.TotalCenteringAttempts);
        Assert.Empty(after.ApplicationCounts);
        Assert.DoesNotContain(Directory.GetFiles(_directory), path => File.ReadAllText(path).Contains("private-fixture.exe"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnavailableHistory_IsPreservedAndNewActivityIsReconciled(bool record)
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 1, SuccessfulCenterings = 1 });
        var original = File.ReadAllBytes(StatsPath);
        CenteringService service;
        using (File.Open(StatsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            service = CreateService();
            Assert.NotNull(service.GetStats().PersistenceError);
            if (record) service.RecordAttempt(true, TimeSpan.FromMilliseconds(4), true, "fresh.exe");
        }
        service.Dispose();
        if (!record) Assert.Equal(original, File.ReadAllBytes(StatsPath));
        var persisted = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Equal(record ? 2 : 1, persisted.SuccessfulCenterings);
        if (record) Assert.Equal("fresh.exe", Assert.Single(persisted.CenteringEvents).ProcessName);
    }

    [Fact]
    public void SharedSessions_AddActivityAndLateExitCannotRestoreResetHistory()
    {
        using var first = CreateService();
        using var second = CreateService();
        first.RecordAttempt(true, TimeSpan.FromMilliseconds(4), true, "one.exe");
        second.RecordAttempt(true, TimeSpan.FromMilliseconds(8), false, "two.exe");
        first.Dispose();
        second.Dispose();
        var both = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Equal(2, both.SuccessfulCenterings);
        Assert.Equal(6, both.AverageResponseTime.TotalMilliseconds);
        Assert.Equal(2, both.CenteringEvents.Count);
        using var resetter = CreateService();
        using var other = CreateService();
        other.RecordAttempt(true, TimeSpan.Zero, true, "before-reset.exe");
        resetter.ResetStats();
        other.RecordAttempt(true, TimeSpan.Zero, true, "after-reset.exe");
        other.Dispose();
        var final = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Equal(1, final.SuccessfulCenterings);
        Assert.Equal("after-reset.exe", Assert.Single(final.CenteringEvents).ProcessName);
    }

    [Fact]
    public void InterruptedCommittedReset_FinishesCleanupBeforeRecovery()
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        var before = new CenteringStatistics { TotalCenteringAttempts = 1 };
        before.ApplicationCounts["private-fixture.exe"] = 1;
        store.SaveStats(before);
        store.SaveStats(before);
        var resetId = Guid.NewGuid();
        File.WriteAllText(StatsPath + ".reset", "pending " + resetId.ToString("N"));
        var after = new StatisticsStore(statsPath: StatsPath).LoadStats();
        Assert.Empty(after.ApplicationCounts);
        Assert.Equal(resetId, after.ResetId);
        Assert.False(File.Exists(StatsPath + ".bak"));
        Assert.Equal(resetId.ToString("N"), File.ReadAllText(StatsPath + ".reset"));
        Assert.DoesNotContain("private-fixture", File.ReadAllText(StatsPath));
    }

    [Fact]
    public void OldFullSnapshotCannotRestoreClearedHistory()
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 1 });
        var old = store.LoadStats();
        using var service = CreateService();
        service.ResetStats();
        Assert.Throws<InvalidOperationException>(() => store.SaveStats(old));
        Assert.Equal(0, store.LoadStats().TotalCenteringAttempts);
    }

    [Fact]
    public void ResetRemovesOnlyOwnedInterruptedStatisticsWrites()
    {
        Directory.CreateDirectory(_directory);
        var abandoned = StatsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var unrelated = StatsPath + ".user-note.tmp";
        File.WriteAllText(abandoned, "private-fixture.exe");
        File.WriteAllText(unrelated, "keep");
        using var app = CreateService();
        app.ResetStats();
        Assert.False(File.Exists(abandoned));
        Assert.Equal("keep", File.ReadAllText(unrelated));
    }

    [Fact]
    public void MissingResetMarkerCannotOverwriteRestoredHistory()
    {
        using (var session = CreateService())
        {
            session.ResetStats();
            session.RecordAttempt(true, TimeSpan.Zero, true, "saved.exe");
        }
        // Make both recovery candidates legitimate post-reset snapshots.
        var store = new StatisticsStore(statsPath: StatsPath);
        store.SaveStats(store.LoadStats());
        var primary = File.ReadAllBytes(StatsPath);
        var backup = File.ReadAllBytes(StatsPath + ".bak");
        File.Delete(StatsPath + ".reset");
        using (var session = CreateService())
        {
            Assert.NotNull(session.GetStats().PersistenceError);
            session.RecordAttempt(true, TimeSpan.Zero, true, "later.exe");
        }
        Assert.Equal(primary, File.ReadAllBytes(StatsPath));
        Assert.Equal(backup, File.ReadAllBytes(StatsPath + ".bak"));
        Assert.ThrowsAny<IOException>(() => store.SaveStats(new CenteringStatistics()));
    }

    [Fact]
    public async Task PeerResetHidesOldHistoryWhileOrphanCleanupIsBlocked()
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        var prior = new CenteringStatistics { TotalCenteringAttempts = 1 };
        prior.ApplicationCounts["private-fixture.exe"] = 1;
        store.SaveStats(prior);
        using var peer = CreateService();
        using var resetter = CreateService();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        peer.StatisticsChanged += (_, _) =>
        {
            var observed = peer.GetStats();
            if (observed.PersistenceError != null && observed.ApplicationCounts.Count == 0) changed.TrySetResult();
        };
        peer.ObserveSharedStatistics();
        var orphan = StatsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (File.Open(orphan, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(resetter.ResetStats);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        Assert.Empty(store.LoadStats().ApplicationCounts);
        Assert.False(File.Exists(orphan));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void PostResetActivityTracksItsObservedGenerationDuringMarkerOutage(bool removeMarker, bool resetAgain, bool lockPrimary)
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        var id = store.ResetHistory();
        var prior = store.LoadStats();
        prior.TotalCenteringAttempts = prior.SuccessfulCenterings = 1;
        store.SaveStats(prior);
        CenteringService session;
        using (ProfileTransaction.Acquire(StatsPath))
        {
            var marker = StatsPath + ".reset";
            if (removeMarker) File.Delete(marker);
            using (lockPrimary ? File.Open(StatsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
            using (removeMarker ? null : File.Open(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                session = CreateService();
                session.RecordAttempt(true, TimeSpan.Zero, true, "during-outage.exe");
            }
            if (removeMarker) File.WriteAllText(marker, id.ToString("N"));
            if (resetAgain) store.ResetHistory();
        }
        session.Dispose();
        var saved = store.LoadStats();
        Assert.Equal(resetAgain ? 0 : 2, saved.SuccessfulCenterings);
        Assert.Equal(!resetAgain, saved.ApplicationCounts.ContainsKey("during-outage.exe"));
    }

    [Fact]
    public async Task QueuedWriterPublishesPeerResetWithoutAnotherMoveOrPoll()
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        var history = new CenteringStatistics { TotalCenteringAttempts = 1 };
        history.ApplicationCounts["private-before-reset.exe"] = 1;
        store.SaveStats(history);
        using var app = CreateService();
        var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.StatisticsChanged += (_, _) =>
        {
            var seen = app.GetStats();
            if (seen.TotalCenteringAttempts == 0 && seen.ApplicationCounts.Count == 0) cleared.TrySetResult();
        };
        using (ProfileTransaction.Acquire(StatsPath))
        {
            app.RecordAttempt(true, TimeSpan.Zero, true, "queued-before-reset.exe");
            Assert.Contains("private-before-reset.exe", app.GetStats().ApplicationCounts.Keys);
            store.ResetHistory();
        }
        await cleared.Task.WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
        Assert.Empty(store.LoadStats().ApplicationCounts);
    }

    [Fact]
    public async Task UnchangedHistoryPublishesRecoveryAfterReadError()
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 1 });
        using var session = CreateService();
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StatisticsChanged += (_, _) =>
        {
            var status = session.GetStats();
            if (status.PersistenceError != null) failed.TrySetResult();
            else if (failed.Task.IsCompleted && status.TotalCenteringAttempts == 1) recovered.TrySetResult();
        };
        using (File.Open(StatsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            session.ObserveSharedStatistics();
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void AmbiguousOperationsAreReportedWithoutReappearingInResetHistory()
    {
        var store = new StatisticsStore(statsPath: StatsPath);
        store.ResetHistory();
        CenteringService session;
        using (ProfileTransaction.Acquire(StatsPath))
        {
            using (File.Open(StatsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (File.Open(StatsPath + ".reset", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                session = CreateService();
                session.RecordAttempt(true, TimeSpan.Zero, true, "unknown-before-recovery.exe");
            }
            session.RecordAttempt(true, TimeSpan.Zero, true, "known-after-recovery.exe");
            Assert.Contains("1 operation", session.GetStats().PersistenceError);
        }
        session.Dispose();
        var after = store.LoadStats();
        Assert.Equal(1, after.SuccessfulCenterings);
        Assert.Equal("known-after-recovery.exe", Assert.Single(after.CenteringEvents).ProcessName);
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
