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
using RadioButton = System.Windows.Controls.RadioButton;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DiagnosticsOptionsTests
{
    private static FakeDebugFileLogger CreateToggleLogger(Dispatcher dispatcher, out Func<bool> allOffUi,
        Func<bool>? shouldFail = null, TaskCompletionSource? entered = null, TaskCompletionSource? release = null)
    {
        var offUi = true;
        allOffUi = () => offUi;
        var logger = new FakeDebugFileLogger("owned-fixture.log", enabled: false);
        logger.OnEnable = () =>
        {
            offUi &= !dispatcher.CheckAccess();
            entered?.TrySetResult();
            release?.Task.GetAwaiter().GetResult();
            if (shouldFail?.Invoke() == true) { logger.LastError = "fixture failure"; return null; }
            logger.LastError = null;
            logger.IsEnabled = true;
            return "owned-fixture.log";
        };
        logger.OnDisable = () => { offUi &= !dispatcher.CheckAccess(); logger.IsEnabled = false; };
        return logger;
    }

    [Fact]
    public Task ResetKeepsDispatcherResponsiveAndReportsCommitOnce() => RunAsync(async () =>
    {
        var page = new StatisticsPage();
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

    [Fact]
    public Task ResetFailureAllowsRetry() => ShowAsync<StatisticsPage>(async page =>
    {
        var status = Assert.IsType<TextBlock>(page.FindName("ResetStatus"));
        var button = Assert.IsType<Button>(page.FindName("ResetButton"));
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
    }, offscreen: false);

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
        var page = new DiagnosticsOptionsPage(logger);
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
        var page = new DiagnosticsOptionsPage(logger);
        try
        {
            await ShowInWindowAsync(page, async (p, window) =>
            {
                var status = Assert.IsType<TextBlock>(p.FindName("FileLoggingStatus"));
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
    public Task FileLogging_TogglesOffUi_ReportsFailure_AndConsoleSettingsStillPersist() => RunAsync(async () =>
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("settings.json"));
        using var theme = new ThemeService(settings, () => false, false);
        using var model = new SettingsViewModel(settings, theme);
        var fail = false;
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out var allOffUi, shouldFail: () => fail);
        await ShowInWindowAsync(new DiagnosticsOptionsPage(logger) { DataContext = model }, async page =>
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
            Assert.NotNull(toggle.FocusVisualStyle);
            var peer = Peer(toggle);
            Assert.Equal("Save diagnostic logs to file", peer.GetName());
            var provider = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.True(logger.IsEnabled); Assert.True(toggle.IsChecked); Assert.True(allOffUi());
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.False(logger.IsEnabled); Assert.False(toggle.IsChecked);
            fail = true;
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.False(logger.IsEnabled); Assert.False(toggle.IsChecked);
            var status = Assert.IsType<TextBlock>(page.FindName("FileLoggingStatus"));
            Assert.Contains("fixture failure", status.Text);
            fail = false;
            provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
            Assert.True(logger.IsEnabled); Assert.True(toggle.IsChecked); Assert.True(toggle.IsEnabled);
            Assert.Equal("File logging is on. View its contents in Logs.", status.Text);
            var console = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
            Assert.NotNull(console.FocusVisualStyle);
            Assert.False(string.IsNullOrWhiteSpace(Peer(console).GetName()));
            console.IsChecked = true; await Idle();
            Assert.Equal(ConsoleLogLevel.Standard, settings.LoadSettings().LogLevel);
            console.IsChecked = false; await Idle();
            Assert.Equal(ConsoleLogLevel.Off, settings.LoadSettings().LogLevel);
        }, 640, 620);
    });

    [Fact]
    public Task FileLoggingStatusNameFollowsRetry() => RunAsync(async () =>
    {
        var fail = true;
        var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out _, shouldFail: () => fail);
        await ShowInWindowAsync(new DiagnosticsOptionsPage(logger), async page =>
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
            var peer = Peer(Assert.IsType<TextBlock>(page.FindName("FileLoggingStatus")));
            toggle.IsChecked = true; await page.PendingFileLoggingChange; await Idle();
            Assert.Equal("File logging was not changed: fixture failure", peer.GetName());
            fail = false;
            toggle.IsChecked = true; await page.PendingFileLoggingChange; await Idle();
            Assert.Equal("File logging is on. View its contents in Logs.", peer.GetName());
        }, offscreen: false);
    });

    [Fact]
    public Task ConsoleSwitchUsesVisibleLabel() => RunAsync(async () =>
    {
        var page = new DiagnosticsOptionsPage();
        await Idle();
        var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
        var row = Assert.IsType<Grid>(toggle.Parent);
        var label = Assert.Single(row.Children.OfType<TextBlock>());
        Assert.False(string.IsNullOrWhiteSpace(label.Text));
        Assert.Equal(label.Text, Peer(toggle).GetName());
    });

    [Theory]
    [InlineData(ConsoleLogLevel.Standard)]
    [InlineData(ConsoleLogLevel.Detailed)]
    [InlineData(ConsoleLogLevel.Verbose)]
    public Task ConsoleLevelSelection_RoundTripsThroughAutomation(ConsoleLogLevel level) => RunAsync(async () =>
    {
        using var dir = new TempDir();
        foreach (var reopening in new[] { false, true })
        {
            using var settings = new SettingsService(dir.File("settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings, theme);
            var logger = CreateToggleLogger(Dispatcher.CurrentDispatcher, out _);
            await ShowInWindowAsync(new DiagnosticsOptionsPage(logger) { DataContext = model }, async page =>
            {
                if (!reopening) { model.EnableConsoleDiagnostics = true; await Idle(); }
                var radios = LogicalChildren(page).OfType<RadioButton>().Select(Peer)
                    .ToDictionary(p => p.GetName(), p => Assert.IsAssignableFrom<ISelectionItemProvider>(p.GetPattern(PatternInterface.SelectionItem)));
                Assert.Equal(3, radios.Count);
                var name = $"{level} diagnostics";
                if (!reopening)
                {
                    if (level == ConsoleLogLevel.Standard) radios["Detailed diagnostics"].Select();
                    radios[name].Select(); await Idle();
                }
                Assert.Equal(name, Assert.Single(radios, x => x.Value.IsSelected).Key);
                Assert.Equal(level, settings.LoadSettings().LogLevel);
            }, offscreen: false);
        }
    });

    [Fact]
    public Task ConsoleLevelsFollowSwitchVisibility() =>
        WithSettingsPageAsync<DiagnosticsOptionsPage>(async (page, _, _) =>
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
            var levels = LogicalChildren(page).OfType<RadioButton>().ToArray();
            Assert.Equal(3, levels.Length);
            Assert.False(toggle.IsChecked);
            Assert.All(levels, level => Assert.False(level.IsVisible));
            toggle.IsChecked = true; await Idle();
            Assert.All(levels, level => Assert.True(level.IsVisible));
            toggle.IsChecked = false; await Idle();
            Assert.All(levels, level => Assert.False(level.IsVisible));
        });
}
