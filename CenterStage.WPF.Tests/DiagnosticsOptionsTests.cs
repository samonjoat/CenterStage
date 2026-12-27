using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CenterStage.Core;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DiagnosticsOptionsTests : IDisposable
{
    private readonly TempDir _logs = new(create: true);
    public void Dispose() => _logs.Dispose();

    private FakeDebugFileLogger CreateToggleLogger(Dispatcher dispatcher, out Func<bool> allOffUi,
        Func<bool>? shouldFail = null, TaskCompletionSource? entered = null, TaskCompletionSource? release = null)
    {
        var offUi = true;
        allOffUi = () => offUi;
        var logger = new FakeDebugFileLogger(enabled: false);
        logger.OnEnable = () =>
        {
            offUi &= !dispatcher.CheckAccess();
            entered?.TrySetResult();
            release?.Task.GetAwaiter().GetResult();
            if (shouldFail?.Invoke() == true) { logger.LastError = "fixture failure"; return null; }
            logger.LastError = null;
            logger.IsEnabled = true;
            var path = _logs.File("owned-fixture.log");
            File.WriteAllText(path, string.Empty);
            return logger.CurrentPath = path;
        };
        logger.OnDisable = () => { offUi &= !dispatcher.CheckAccess(); logger.IsEnabled = false; logger.CurrentPath = null; };
        return logger;
    }

    [Fact]
    public Task ResetKeepsDispatcherResponsiveAndReportsCommitOnce() => RunAsync(async () =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics { TotalCenteringAttempts = 1, FailedCenterings = 1 });
        var page = new StatisticsPage { DataContext = model };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var pending = page.ResetConfirmedAsync(() =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            model.UpdateStats(new CenteringStatistics { TotalCenteringAttempts = 2, FailedCenterings = 2 });
            await Idle();
            Assert.False(((Button)page.FindName("ResetButton")).IsEnabled);
            Assert.Equal("Clearing statistics…", ((TextBlock)page.FindName("ResetStatus")).Text);
            await page.ResetConfirmedAsync(() => throw new Exception("duplicate reset"));
        }
        finally { release.Set(); }
        await pending;
        Assert.True(((Button)page.FindName("ResetButton")).IsEnabled);
        Assert.Equal("Statistics cleared.", ((TextBlock)page.FindName("ResetStatus")).Text);
    });

    private sealed class StatisticsSource : ICenteringService
    {
        public bool Fail { get; set; } = true;
        public CenteringStatistics Report { get; set; } = new() { SuccessfulCenterings = 4, TotalCenteringAttempts = 4 };
        public CenteringStatistics GetStats() => Fail ? throw new IOException("fixture unavailable") : Report.Clone();
        public event EventHandler? StatisticsChanged;
        public void Notify() => StatisticsChanged?.Invoke(this, EventArgs.Empty);
        public void Dispose() => StatisticsChanged = null;
        public void ResetStats() => throw new NotSupportedException();
        public bool CenterWindow(IntPtr windowHandle, bool isManual = false) => throw new NotSupportedException();
        public bool CenterWindowWhenValid(IntPtr windowHandle, Func<bool> canMove) => throw new NotSupportedException();
        public CenteringOutcome CenterWindowGuarded(IntPtr windowHandle, bool isManual, Func<bool> canMove,
            Func<bool> isActive) => throw new NotSupportedException();
    }

    [Fact]
    public Task UnavailableStatisticsDoNotDisplayInventedTotalsOrActivity() => RunAsync(async () =>
    {
        using var source = new StatisticsSource();
        var page = new StatisticsPage(new StatisticsResetCommand(), source);
        await ShowInWindowAsync(page, async (loaded, window) =>
        {
            var labels = Descendants(loaded).OfType<TextBlock>().ToArray();
            var total = Assert.Single(labels, text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "WindowsCentered");
            var applications = Assert.Single(labels, text => text.Text == "Top Applications");
            var chart = Assert.Single(Descendants(loaded).OfType<ActivityTimeline>());
            var periods = new[] { loaded.TodayButton, loaded.WeekButton, loaded.MonthButton };
            void CheckUnavailable()
            {
                Assert.Contains(labels, text => text.IsVisible && text.Text.Contains("Reopen Statistics"));
                Assert.False(total.IsVisible);
                Assert.False(chart.IsVisible);
                Assert.All(periods, button => Assert.False(button.IsEnabled));
                Assert.False(applications.IsVisible);
            }
            CheckUnavailable();
            window.Content = null;
            await Idle();
            source.Fail = false;
            window.Content = loaded;
            await Idle();
            Assert.True(total.IsVisible);
            Assert.Equal("4", total.Text);
            Assert.True(chart.IsVisible);
            Assert.All(periods, button => Assert.True(button.IsEnabled));
            Assert.True(applications.IsVisible);
            source.Fail = true;
            source.Notify();
            await Idle();
            CheckUnavailable();
        });
    });

    [Fact]
    public Task UnreadableHistoryCannotBeExportedAsZeroWhenGetStatsReturnsNormally() => RunAsync(async () =>
    {
        using var settings = new SettingsService(_logs.File("settings.json"));
        var path = _logs.File("history.json");
        File.WriteAllText(path, "{");
        var monitors = new MonitorService();
        using var engine = new CenteringService(new WindowBoundsService(), monitors, new WindowStateService(
            new WindowDetectionService(), new ApplicationExclusionService(), settings, monitors),
            new NotificationService(), settings, statsStore: new StatisticsStore(statsPath: path));
        var page = new StatisticsPage(new StatisticsResetCommand(), engine);
        await ShowInWindowAsync(page, (loaded, _) =>
        {
            var report = Assert.IsType<StatisticsViewModel>(loaded.DataContext);
            Assert.False(report.HasStatistics);
            Assert.False(string.IsNullOrWhiteSpace(report.PersistenceError));
            Assert.True(report.ReportAvailable);
            Assert.False(loaded.ExportButton.IsEnabled);
            Assert.False(DisplayedTotal(loaded).IsVisible);
            Assert.False(Assert.Single(Descendants(loaded).OfType<ActivityTimeline>()).IsVisible);
            Assert.False(loaded.TodayButton.IsEnabled);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task ResetCanClearASavedLastCenteringWithoutCounters() => RunAsync(async () =>
    {
        using var settings = new SettingsService(_logs.File("settings.json"));
        var store = new StatisticsStore(statsPath: _logs.File("history.json"));
        var last = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        store.SaveStats(new CenteringStatistics { LastCenteringTime = last });
        var monitors = new MonitorService();
        using var engine = new CenteringService(new WindowBoundsService(), monitors, new WindowStateService(
            new WindowDetectionService(), new ApplicationExclusionService(), settings, monitors),
            new NotificationService(), settings, statsStore: store);
        var page = new StatisticsPage(new StatisticsResetCommand(), engine);
        await ShowInWindowAsync(page, async (loaded, _) =>
        {
            Assert.Equal(last, engine.GetStats().LastCenteringTime);
            Assert.Equal(0, engine.GetStats().TotalCenteringAttempts);
            Assert.True(loaded.ResetButton.IsEnabled);
            await loaded.ResetConfirmedAsync(engine.ResetStats);
            await Idle();
            Assert.Equal(default(DateTime), store.LoadStats().LastCenteringTime);
            Assert.False(loaded.ResetButton.IsEnabled);
        });
    });

    [Fact]
    public Task ResetCanClearSavedExclusionSkipsWithoutAnyAttempts() => RunAsync(async () =>
    {
        using var settings = new SettingsService(_logs.File("settings.json"));
        var store = new StatisticsStore(statsPath: _logs.File("history.json"));
        store.SaveStats(new CenteringStatistics { SkippedDueToExclusions = 3 });
        var monitors = new MonitorService();
        using var engine = new CenteringService(new WindowBoundsService(), monitors, new WindowStateService(
            new WindowDetectionService(), new ApplicationExclusionService(), settings, monitors),
            new NotificationService(), settings, statsStore: store);
        var page = new StatisticsPage(new StatisticsResetCommand(), engine);
        await ShowInWindowAsync(page, async (loaded, _) =>
        {
            Assert.Equal(3, engine.GetStats().SkippedDueToExclusions);
            Assert.Equal(0, engine.GetStats().TotalCenteringAttempts);
            Assert.True(loaded.ResetButton.IsEnabled);
            await loaded.ResetConfirmedAsync(engine.ResetStats);
            await Idle();
            Assert.Equal(0, store.LoadStats().SkippedDueToExclusions);
            Assert.False(loaded.ResetButton.IsEnabled);
        });
    });

    private static TextBlock DisplayedTotal(StatisticsPage page) =>
        Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
            text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "WindowsCentered");

    [Fact]
    public Task ZeroAppCountsDoNotUnlockUnconfirmedTotalsOrCsv() => RunAsync(async () =>
    {
        using var source = new StatisticsSource { Fail = false };
        source.Report = new CenteringStatistics
        {
            ApplicationCounts = { ["pwsh.exe"] = 0 }, PersistenceError = "Save failed"
        };
        await ShowInWindowAsync(new StatisticsPage(new StatisticsResetCommand(), source), async (loaded, _) =>
        {
            var report = Assert.IsType<StatisticsViewModel>(loaded.DataContext);
            Assert.False(loaded.ExportButton.IsEnabled);
            Assert.False(DisplayedTotal(loaded).IsVisible);
            Assert.Empty(report.TopApplications);
            Assert.True(loaded.ResetButton.IsEnabled);

            source.Report.ApplicationCounts["powershell.exe"] = 2;
            source.Notify();
            await Idle();
            Assert.True(loaded.ExportButton.IsEnabled);
            Assert.Equal("PowerShell", Assert.Single(report.TopApplications).AppName);
            Assert.Contains("\"PowerShell\",\"2\"", CenterStage.WPF.Models.StatisticsExport.Format(report));
        });
    });

    [Fact]
    public Task RecordedTimeRemainsExportableWithAStorageWarning() => RunAsync(async () =>
    {
        using var source = new StatisticsSource { Fail = false };
        source.Report = new CenteringStatistics
        {
            LastCenteringTime = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc),
            PersistenceError = "Save failed"
        };
        await ShowInWindowAsync(new StatisticsPage(new StatisticsResetCommand(), source), async (loaded, _) =>
        {
            var report = Assert.IsType<StatisticsViewModel>(loaded.DataContext);
            var csv = CenterStage.WPF.Models.StatisticsExport.Format(report);
            Assert.Contains("2026-01-02T12:00:00.0000000Z", csv);
            Assert.Contains("Saved history may be incomplete.", csv);
            Assert.False(DisplayedTotal(loaded).IsVisible);
            Assert.True(loaded.ExportButton.IsEnabled);

            source.Report = new CenteringStatistics { PersistenceError = "History unreadable" };
            source.Notify();
            await Idle();
            Assert.False(loaded.ExportButton.IsEnabled);
        });
    });

    [Fact]
    public Task ExclusionOnlyReportWithSaveWarningCanExportItsRecordedSkips() => RunAsync(async () =>
    {
        using var source = new StatisticsSource { Fail = false };
        source.Report = new CenteringStatistics { SkippedDueToExclusions = 3, PersistenceError = "Save failed" };
        var page = new StatisticsPage(new StatisticsResetCommand(), source);
        await ShowInWindowAsync(page, async (loaded, _) =>
        {
            Assert.False(DisplayedTotal(loaded).IsVisible);
            var report = Assert.IsType<StatisticsViewModel>(loaded.DataContext);
            var csv = CenterStage.WPF.Models.StatisticsExport.Format(report);
            Assert.Contains("\"Skipped Due to Exclusions\",\"3\"", csv);
            Assert.Contains("\"Warning\",\"Saved history may be incomplete.\"", csv);
            Assert.True(loaded.ExportButton.IsEnabled);

            source.Report = new CenteringStatistics { PersistenceError = "History unreadable" };
            source.Notify();
            await Idle();
            Assert.False(loaded.ExportButton.IsEnabled);
        });
    });

    [Fact]
    public Task ExportRechecksEmptyHistoryWarningsOnRefreshAndResetCompletion() => RunAsync(async () =>
    {
        using var source = new StatisticsSource { Fail = false };
        source.Report.PersistenceError = "Save failed";
        var page = new StatisticsPage(new StatisticsResetCommand(), source);
        await ShowInWindowAsync(page, async (loaded, _) =>
        {
            Assert.True(loaded.ExportButton.IsEnabled);
            var total = DisplayedTotal(loaded);
            Assert.True(total.IsVisible);
            source.Report = new CenteringStatistics { PersistenceError = "History unreadable" };
            source.Notify();
            await Idle();
            Assert.False(loaded.ExportButton.IsEnabled);
            Assert.False(total.IsVisible);
            await loaded.ResetConfirmedAsync(() => throw new IOException("Reset failed"));
            Assert.False(loaded.ExportButton.IsEnabled);
            source.Report = new CenteringStatistics();
            source.Notify();
            await Idle();
            Assert.True(loaded.ExportButton.IsEnabled);
            Assert.True(total.IsVisible);
            Assert.Equal("0", total.Text);
            Assert.True(loaded.TodayButton.IsEnabled);
        });
    });

    [Fact]
    public Task FailedStatisticsLoadCannotBeExportedAsZeroHistory() => RunAsync(async () =>
    {
        using var source = new StatisticsSource();
        var page = new StatisticsPage(new StatisticsResetCommand(), source);
        await ShowInWindowAsync(page, async (loaded, window) =>
        {
            Assert.False(loaded.ExportButton.IsEnabled);
            Assert.Contains("unavailable", Assert.IsType<StatisticsViewModel>(loaded.DataContext).PersistenceError);
            window.Content = null;
            await Idle();
            source.Fail = false;
            window.Content = loaded;
            await Idle();
            Assert.True(loaded.ExportButton.IsEnabled);
            Assert.Equal(4, Assert.IsType<StatisticsViewModel>(loaded.DataContext).WindowsCentered);
            source.Fail = true;
            source.Notify();
            await Idle();
            Assert.False(loaded.ExportButton.IsEnabled);
            Assert.Contains("unavailable", Assert.IsType<StatisticsViewModel>(loaded.DataContext).PersistenceError);
        });
    });

    [Fact]
    public Task ReopenedStatisticsWaitsForTheOriginalReset() => RunAsync(async () =>
    {
        using var source = new StatisticsSource { Fail = false };
        var owner = new StatisticsResetCommand();
        var original = new StatisticsPage(owner, source);
        using var release = new ManualResetEventSlim();
        Task pending = Task.CompletedTask;
        try
        {
            await ShowInWindowAsync(original, page =>
            {
                pending = page.ResetConfirmedAsync(() =>
                {
                    if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                    throw new IOException("Reset could not finish");
                });
                return Task.CompletedTask;
            });
            await ShowInWindowAsync(new StatisticsPage(owner, source), async page =>
            {
                Assert.False(page.ExportButton.IsEnabled);
                Assert.False(page.ResetButton.IsEnabled);
                Assert.Equal("Clearing statistics…", page.ResetStatus.Text);
                release.Set();
                await pending;
                await Idle();
                Assert.Equal("Reset could not finish", page.ResetStatus.Text);
                Assert.True(page.ExportButton.IsEnabled);
                Assert.True(page.ResetButton.IsEnabled);
            });
        }
        finally { release.Set(); await pending; }
    });

    [Fact]
    public Task ExportWaitsForResetToFinishEvenOnFailure() => RunAsync(async () =>
    {
        var page = new StatisticsPage();
        var actions = Assert.IsType<DockPanel>(page.ResetHost.Parent);
        var export = actions.Children.OfType<Button>().Single(button => Equals(button.Content, "Export CSV"));
        Assert.True(export.IsEnabled);
        using var release = new ManualResetEventSlim();
        var pending = page.ResetConfirmedAsync(() =>
        {
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            throw new IOException("History unavailable");
        });
        try { Assert.False(export.IsEnabled); }
        finally { release.Set(); await pending; }
        Assert.True(export.IsEnabled);
        Assert.Equal("History unavailable", page.ResetStatus.Text);
    });

    [Fact]
    public Task ResetFailureAllowsRetry() => ShowAsync<StatisticsPage>(async page =>
    {
        var status = Assert.IsType<TextBlock>(page.FindName("ResetStatus"));
        var button = Assert.IsType<Button>(page.FindName("ResetButton"));
        Assert.False(button.IsEnabled);
        var model = Assert.IsType<StatisticsViewModel>(page.DataContext);
        model.UpdateStats(new CenteringStatistics { TotalCenteringAttempts = 1, FailedCenterings = 1 });
        await Idle();
        Assert.True(button.IsEnabled);
        await page.ResetConfirmedAsync(() => throw new IOException("History unavailable"));
        Assert.Equal("History unavailable", status.Text);
        var peer = Peer(status);
        Assert.Equal("History unavailable", peer.GetName());
        Assert.True(button.IsEnabled);
        var retries = 0;
        await page.ResetConfirmedAsync(() => Interlocked.Increment(ref retries));
        Assert.Equal(1, retries);
        Assert.Equal("Statistics cleared.", status.Text);
        Assert.Equal("Statistics cleared.", peer.GetName());
        Assert.True(button.IsEnabled);
        model.UpdateStats(new CenteringStatistics());
        await Idle();
        Assert.False(button.IsEnabled);
    }, offscreen: false);

    [Fact]
    public Task ResetButtonConfirmsAgainstTheDisplayedHistoryAndRestoresFocus() =>
        WithMainWindowAsync(async (window, settings) =>
        {
            using var dir = new TempDir(create: true);
            var store = new StatisticsStore(statsPath: dir.File("history.json"));
            store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 1, FailedCenterings = 1 });
            var monitors = new MonitorService();
            using var engine = new CenteringService(new WindowBoundsService(), monitors, new WindowStateService(
                new WindowDetectionService(), new ApplicationExclusionService(), settings, monitors),
                new NotificationService(), settings, statsStore: store);
            var page = new StatisticsPage(new StatisticsResetCommand(), engine);
            window.NavigateToPage(page, window.StatisticsNavButton);
            await Idle();
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.StatisticsChanged += (_, _) => completed.TrySetResult();
            foreach (var accept in new[] { false, true })
            {
                Assert.True(page.ResetButton.Focus());
                var check = window.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Assert.Single(window.OwnedWindows.OfType<AppDialog>());
                    try
                    {
                        Assert.Equal("Reset statistics?", dialog.Title);
                        Assert.Equal(1, store.LoadStats().TotalCenteringAttempts);
                        Assert.True(dialog.CancelAction.IsKeyboardFocused);
                        (accept ? dialog.PrimaryAction : dialog.CancelAction).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    finally { if (dialog.IsVisible) dialog.Close(); }
                }, DispatcherPriority.ApplicationIdle);
                page.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await check;
                if (accept) await completed.Task.WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
                await Idle();
                Assert.Equal(accept ? 0 : 1, store.LoadStats().TotalCenteringAttempts);
                if (!accept) Assert.True(page.ResetButton.IsKeyboardFocused);
                Assert.False(window.DialogShade.IsVisible);
            }
            window.NavigateToGeneralSettings();
        }, showActivated: true);

    [Fact]
    public Task ClosingImmediatelyAfterConfirmationDrainsTheQueuedReset() => RunAsync(async () =>
    {
        using var dir = new TempDir(create: true);
        var pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 1);
        using var release = new ManualResetEventSlim();
        var busy = Task.Factory.StartNew(() => release.Wait(TimeSpan.FromSeconds(5)), CancellationToken.None,
            TaskCreationOptions.None, pair.ExclusiveScheduler);
        try
        {
            using var settings = new SettingsService(dir.File("settings.json"));
            var store = new StatisticsStore(statsPath: dir.File("history.json"));
            store.SaveStats(new CenteringStatistics { TotalCenteringAttempts = 1 });
            var bounds = new WindowBoundsService();
            var monitors = new MonitorService();
            using var engine = new CenteringService(bounds, monitors, new WindowStateService(new WindowDetectionService(),
                new ApplicationExclusionService(), settings, monitors), new NotificationService(), settings, statsStore: store);
            var owner = new StatisticsResetCommand(pair.ExclusiveScheduler);
            var page = new StatisticsPage(owner);
            var result = page.ResetConfirmedAsync(engine.ResetStats);
            Assert.False(result.IsCompleted);
            release.Set();
            Assert.Null(owner.Drain());
            engine.Dispose();
            Assert.Equal(0, store.LoadStats().TotalCenteringAttempts);
            await result;
        }
        finally { release.Set(); await busy; pair.Complete(); await pair.Completion; }
    });

    [Fact]
    public Task FileLoggingSwitchUnavailableDuringChange() => RunAsync(async () =>
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out _, entered: entered, release: release);
        var page = new DebugLogsPage(logger, null);
        try
        {
            await ShowInWindowAsync(page, async _ =>
            {
                var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
                var peer = Peer(toggle);
                Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle)).Toggle();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.False(peer.IsEnabled(), "The logging switch must be unavailable during a pending change.");
                release.TrySetResult();
                await page.PendingFileLoggingChange;
                Assert.True(peer.IsEnabled());
                Assert.True(toggle.IsChecked);
                Assert.True(logger.IsEnabled);
            }, offscreen: false);
        }
        finally { release.TrySetResult(); await page.PendingFileLoggingChange; }
    });

    [Fact]
    public Task LeavingLoggingDuringAChange_DoesNotLoseTheRequestOrUpdateAnUnloadedView() => RunAsync(async () =>
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out _, entered: entered, release: release);
        var page = new DebugLogsPage(logger, null);
        try
        {
            await ShowInWindowAsync(page, async (p, window) =>
            {
                var status = Assert.IsType<TextBlock>(p.FindName("StatusText"));
                Assert.True(StatusAnnouncement.IsListening(status));
                Assert.IsType<ToggleButton>(p.FindName("FileLoggingSwitch")).IsChecked = true;
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                window.Content = null; await Idle();
                Assert.False(StatusAnnouncement.IsListening(status));
                release.TrySetResult();
                await p.PendingFileLoggingChange;
                Assert.True(logger.IsEnabled);
                Assert.False(p.IsLoaded);
                window.Content = p; await Idle();
                Assert.True(Assert.IsType<ToggleButton>(p.FindName("FileLoggingSwitch")).IsChecked);
            }, 640, 620);
        }
        finally { release.TrySetResult(); }
    });

    [Fact]
    public Task FileLogging_TogglesOffUi_ReportsFailure_AndLeavesConsoleSettingsUntouched() => RunAsync(async () =>
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("settings.json"));
        using var theme = new ThemeService(settings, () => false, false);
        using var model = new SettingsViewModel(settings, theme);
        var fail = false;
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out var allOffUi, shouldFail: () => fail);
        await ShowInWindowAsync(new DebugLogsPage(logger, null) { DataContext = model }, async page =>
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
            Assert.NotNull(toggle.FocusVisualStyle);
            var peer = Peer(toggle);
            Assert.Equal("Enable logging", peer.GetName());
            var provider = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.True(logger.IsEnabled); Assert.True(toggle.IsChecked); Assert.True(allOffUi());
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.False(logger.IsEnabled); Assert.False(toggle.IsChecked);
            fail = true;
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.False(logger.IsEnabled); Assert.False(toggle.IsChecked);
            var status = Assert.IsType<TextBlock>(page.FindName("StatusText"));
            Assert.Contains("fixture failure", status.Text);
            fail = false;
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.True(logger.IsEnabled); Assert.True(toggle.IsChecked); Assert.True(toggle.IsEnabled);
            Assert.Equal("0 entries", status.Text);
            Assert.Null(page.FindName("EnableConsoleDiagnosticsSwitch"));
            Assert.Equal(ConsoleLogLevel.Off, settings.LoadSettings().LogLevel);
        }, 640, 620);
    });

    private sealed class HeldContinuation : SynchronizationContext
    {
        internal TaskCompletionSource<Action> Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback d, object? state) => Posted.SetResult(() => d(state));
    }

    [Fact]
    public Task LateInitialLoadCannotConsumeLoggingChangeFailure() => RunAsync(async () =>
    {
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out _, shouldFail: () => true);
        var page = new DebugLogsPage(logger, null);
        var held = new HeldContinuation();
        SynchronizationContext? previous = null;
        // Hold the continuation of the initial page load, not the background read itself.
        page.DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not DebugLogViewModel) return;
            previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(held);
        };
        page.Loaded += (_, _) => SynchronizationContext.SetSynchronizationContext(previous);
        await ShowInWindowAsync(page, async p =>
        {
            var finishInitialLoad = await held.Posted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var viewer = Assert.IsType<DebugLogViewModel>(p.DataContext);
            var released = false;
            viewer.PropertyChanged += (_, _) =>
            {
                if (released || viewer.Status != "Loading log snapshot...") return;
                released = true;
                finishInitialLoad();
            };
            Assert.IsType<ToggleButton>(p.FindName("FileLoggingSwitch")).IsChecked = true;
            await p.PendingFileLoggingChange;
            Assert.True(released);
            Assert.Equal("File logging was not changed: fixture failure", viewer.Status);
        });
    });

    [Fact]
    public Task FileLoggingStatusNameFollowsRetry() => RunAsync(async () =>
    {
        var fail = true;
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out _, shouldFail: () => fail);
        await ShowInWindowAsync(new DebugLogsPage(logger, null), async page =>
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
            var peer = Peer(Assert.IsType<TextBlock>(page.FindName("StatusText")));
            toggle.IsChecked = true; await page.PendingFileLoggingChange; await Idle();
            Assert.Equal("File logging was not changed: fixture failure", peer.GetName());
            fail = false;
            toggle.IsChecked = true; await page.PendingFileLoggingChange; await Idle();
            Assert.Equal("0 entries", peer.GetName());
        }, offscreen: false);
    });
}
