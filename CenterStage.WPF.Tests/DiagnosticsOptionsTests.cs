using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DiagnosticsOptionsTests
{
    [Fact]
    public Task ResetKeepsDispatcherResponsiveAndReportsCommitOnce() => WpfTestThread.Run(async () =>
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
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(((Button)page.FindName("ResetButton")).IsEnabled);
            Assert.Equal("Clearing statistics…", ((TextBlock)page.FindName("ResetStatus")).Text);
            await page.ResetConfirmedAsync(() => throw new Exception("duplicate reset"));
        }
        finally { release.Set(); }
        await pending;
        Assert.True(((Button)page.FindName("ResetButton")).IsEnabled);
        Assert.Equal("Statistics cleared.", ((TextBlock)page.FindName("ResetStatus")).Text);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ResetFailureAllowsRetry() => WpfTestThread.Run(async () =>
    {
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            var status = Assert.IsType<TextBlock>(page.FindName("ResetStatus"));
            var button = Assert.IsType<Button>(page.FindName("ResetButton"));
            await page.ResetConfirmedAsync(() => throw new IOException("History unavailable"));
            Assert.Equal("History unavailable", status.Text);
            Assert.True(button.IsEnabled);
            var retries = 0;
            await page.ResetConfirmedAsync(() => Interlocked.Increment(ref retries));
            Assert.Equal(1, retries);
            Assert.Equal("Statistics cleared.", status.Text);
            Assert.True(button.IsEnabled);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ClosingImmediatelyAfterConfirmationDrainsTheQueuedReset() => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.Reset.");
        var pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 1);
        using var release = new ManualResetEventSlim();
        var busy = Task.Factory.StartNew(() => release.Wait(TimeSpan.FromSeconds(5)), CancellationToken.None,
            TaskCreationOptions.None, pair.ExclusiveScheduler);
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            var store = new StatisticsStore(statsPath: Path.Combine(root.FullName, "history.json"));
            store.SaveStats(new CenterStage.Core.CenteringStatistics { TotalCenteringAttempts = 1 });
            var bounds = new WindowBoundsService();
            var monitors = new MonitorService();
            using var engine = new CenteringService(bounds, monitors, new WindowStateService(new WindowDetectionService(),
                new ApplicationExclusionService(), settings, monitors), new NotificationService(), settings, statsStore: store);
            var owner = new CenterStage.WPF.Services.StatisticsResetCommand(pair.ExclusiveScheduler);
            var page = new StatisticsPage(owner);
            var result = page.ResetConfirmedAsync(engine.ResetStats);
            Assert.False(result.IsCompleted);
            release.Set();
            Assert.Null(owner.Drain());
            engine.Dispose();
            Assert.Equal(0, store.LoadStats().TotalCenteringAttempts);
            await result;
        }
        finally { release.Set(); await busy; pair.Complete(); await pair.Completion; root.Delete(true); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task LeavingLoggingDuringAChange_DoesNotLoseTheRequestOrUpdateAnUnloadedView()
    {
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub(Dispatcher.CurrentDispatcher)
            {
                Entered = new(TaskCreationOptions.RunContinuationsAsynchronously),
                Release = new(TaskCreationOptions.RunContinuationsAsynchronously)
            };
            var page = new DiagnosticsOptionsPage(logger);
            var window = new Window { Content = page, Width = 640, Height = 620, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); await Idle();
                var status = Assert.IsType<TextBlock>(page.FindName("FileLoggingStatus"));
                Assert.True(CenterStage.WPF.Helpers.StatusAnnouncement.IsListening(status));
                Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch")).IsChecked = true;
                await logger.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                window.Content = null; await Idle();
                Assert.False(CenterStage.WPF.Helpers.StatusAnnouncement.IsListening(status));
                logger.Release.TrySetResult();
                await page.PendingFileLoggingChange;
                Assert.True(logger.IsEnabled);
                Assert.False(page.IsLoaded);
                window.Content = page; await Idle();
                Assert.True(Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch")).IsChecked);
            }
            finally { logger.Release.TrySetResult(); window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task FileLogging_TogglesOffUi_ReportsFailure_AndConsoleSettingsStillPersist()
    {
        return WpfTestThread.Run(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                using var settings = new SettingsService(Path.Combine(root, "settings.json"));
                using var theme = new ThemeService(settings, () => false, false);
                using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
                var logger = new LoggerStub(Dispatcher.CurrentDispatcher);
                var page = new DiagnosticsOptionsPage(logger) { DataContext = model };
                var window = new Window { Content = page, Width = 640, Height = 620, Left = -10000, Top = -10000,
                    ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); await Idle();
                    var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
                    Assert.NotNull(toggle.FocusVisualStyle);
                    var peer = FrameworkElementAutomationPeer.CreatePeerForElement(toggle)!;
                    Assert.Equal("Save diagnostic logs to file", peer.GetName());
                    var provider = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
                    provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
                    Assert.True(logger.IsEnabled); Assert.True(toggle.IsChecked);
                    Assert.True(logger.AllChangesOffUi);
                    provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
                    Assert.False(logger.IsEnabled); Assert.False(toggle.IsChecked);
                    logger.Fail = true;
                    provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
                    Assert.False(logger.IsEnabled); Assert.False(toggle.IsChecked);
                    var status = Assert.IsType<TextBlock>(page.FindName("FileLoggingStatus"));
                    Assert.Contains("fixture failure", status.Text);
                    logger.Fail = false;
                    provider.Toggle(); await page.PendingFileLoggingChange; await Idle();
                    Assert.True(logger.IsEnabled);
                    Assert.True(toggle.IsChecked);
                    Assert.True(toggle.IsEnabled);
                    Assert.Equal("File logging is on. View its contents in Logs.", status.Text);
                    var console = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
                    Assert.NotNull(console.FocusVisualStyle);
                    Assert.False(string.IsNullOrWhiteSpace(FrameworkElementAutomationPeer.CreatePeerForElement(console)!.GetName()));
                    console.IsChecked = true; await Idle();
                    Assert.Equal(ConsoleLogLevel.Standard, settings.LoadSettings().LogLevel);
                    console.IsChecked = false; await Idle();
                    Assert.Equal(ConsoleLogLevel.Off, settings.LoadSettings().LogLevel);
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    [Fact]
    public Task FileLoggingStatusNameFollowsRetry() => WpfTestThread.Run(async () =>
    {
        var logger = new LoggerStub(Dispatcher.CurrentDispatcher) { Fail = true };
        var page = new DiagnosticsOptionsPage(logger);
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            var toggle = Assert.IsType<ToggleButton>(page.FindName("FileLoggingSwitch"));
            var status = Assert.IsType<TextBlock>(page.FindName("FileLoggingStatus"));
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(status)!;
            toggle.IsChecked = true; await page.PendingFileLoggingChange; await Idle();
            Assert.Equal("File logging was not changed: fixture failure", peer.GetName());
            logger.Fail = false;
            toggle.IsChecked = true; await page.PendingFileLoggingChange; await Idle();
            Assert.Equal("File logging is on. View its contents in Logs.", peer.GetName());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ConsoleSwitchUsesVisibleLabel() => WpfTestThread.Run(async () =>
    {
        var page = new DiagnosticsOptionsPage();
        await Idle();
        var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
        var row = Assert.IsType<Grid>(toggle.Parent);
        var label = Assert.Single(row.Children.OfType<TextBlock>());
        Assert.False(string.IsNullOrWhiteSpace(label.Text));
        Assert.Equal(label.Text, FrameworkElementAutomationPeer.CreatePeerForElement(toggle)!.GetName());

    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(ConsoleLogLevel.Standard)]
    [InlineData(ConsoleLogLevel.Detailed)]
    [InlineData(ConsoleLogLevel.Verbose)]
    public Task ConsoleLevelSelection_RoundTripsThroughAutomation(ConsoleLogLevel level) => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.ConsoleLevel.");
        try
        {
            foreach (var reopening in new[] { false, true })
            {
                using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
                using var theme = new ThemeService(settings, () => false, false);
                using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
                var page = new DiagnosticsOptionsPage(new LoggerStub(Dispatcher.CurrentDispatcher)) { DataContext = model };
                var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); await Idle();
                    if (!reopening) { model.EnableConsoleDiagnostics = true; await Idle(); }
                    var radios = RadioButtons(page).Select(r => FrameworkElementAutomationPeer.CreatePeerForElement(r)!)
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
                }
                finally { window.Close(); }
            }
        }
        finally { root.Delete(true); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ConsoleLevelsFollowSwitchVisibility() => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.ConsoleVisibility.");
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new DiagnosticsOptionsPage(new LoggerStub(Dispatcher.CurrentDispatcher)) { DataContext = model };
            var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); await Idle();
                var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
                var levels = RadioButtons(page).ToArray();
                Assert.Equal(3, levels.Length);
                Assert.False(toggle.IsChecked);
                Assert.All(levels, level => Assert.False(level.IsVisible));
                toggle.IsChecked = true; await Idle();
                Assert.All(levels, level => Assert.True(level.IsVisible));
                toggle.IsChecked = false; await Idle();
                Assert.All(levels, level => Assert.False(level.IsVisible));
            }
            finally { window.Close(); }
        }
        finally { root.Delete(true); }
    }, TestContext.Current.CancellationToken);

    private static IEnumerable<RadioButton> RadioButtons(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            if (child is RadioButton radio) yield return radio;
            else foreach (var nested in RadioButtons(child)) yield return nested;
    }

    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private sealed class LoggerStub(Dispatcher dispatcher) : IDebugFileLogger
    {
        public bool IsEnabled { get; private set; }
        public bool Fail;
        public bool AllChangesOffUi = true;
        public TaskCompletionSource? Entered, Release;
        public long DroppedMessageCount => 0;
        public string? LastError => Fail ? "fixture failure" : null;
        public string? GetCurrentLogFilePath() => IsEnabled ? "owned-fixture.log" : null;
        public string? EnableDebugLogging()
        {
            AllChangesOffUi &= !dispatcher.CheckAccess();
            Entered?.TrySetResult(); Release?.Task.GetAwaiter().GetResult();
            if (Fail) return null;
            IsEnabled = true; return GetCurrentLogFilePath();
        }
        public void DisableDebugLogging() { AllChangesOffUi &= !dispatcher.CheckAccess(); IsEnabled = false; }
        public DebugLogClearResult ClearLogFile() => throw new InvalidOperationException("Test must not clear logs.");
    }
}
