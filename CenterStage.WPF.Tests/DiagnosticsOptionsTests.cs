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
                    Assert.Contains("fixture failure", Assert.IsType<TextBlock>(page.FindName("FileLoggingStatus")).Text);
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
