using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using WindowState = System.Windows.WindowState;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class WindowBehaviorTests
{
    [Theory]
    [InlineData(300)]
    [InlineData(375)]
    public Task General_ResumesOnlyTheMasterAndShowsStoredTiming(int milliseconds) =>
        WithMainWindowAsync(async (window, settings) =>
        {
            var page = (FrameworkElement)((ContentControl)window.FindName("PageContent")).Content;
            Assert.Equal(milliseconds, ((Slider)page.FindName("timeoutSlider")).Value);
            var resume = Assert.IsType<Button>(page.FindName("ResumeButton"));
            Assert.True(resume.IsVisible);
            resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.True(settings.LoadSettings().IsEnabled);
            Assert.False(settings.LoadSettings().AutoCenterNewWindows);
            Assert.False(resume.IsVisible);
        }, prepare: s => s.UpdateSettings(v => { v.IsEnabled = false; v.AutoCenterNewWindows = false; v.HotkeyTimeout = TimeSpan.FromMilliseconds(milliseconds); }));

    [Fact]
    public Task BusyPeerLeavesGeneralResponsiveAndTheFailedFieldCanBeRetried() => RunAsync(async () =>
    {
        using var dir = new TempDir(create: true);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var path = dir.File("settings.json");
            using var peer = new SettingsService(path);
            using var service = new SettingsService(path);
            using var theme = new ThemeService(service, () => false, false);
            using var model = new SettingsViewModel(service, theme);
            var saving = Task.Run(() => peer.UpdateSettings(s =>
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException();
                s.ShowNotifications = true;
            }));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var started = Stopwatch.GetTimestamp();
            try
            {
                model.AutoCenterNewWindows = false;
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(1));
                Assert.Contains("Try again", model.SaveError);
                Assert.True(model.AutoCenterNewWindows);
            }
            finally { release.Set(); await saving; }
            model.AutoCenterNewWindows = false;
            using var reopened = new SettingsService(path);
            Assert.False(reopened.LoadSettings().AutoCenterNewWindows);
            Assert.True(reopened.LoadSettings().ShowNotifications);
        }
        finally { release.Set(); }
    });

    [Fact]
    public Task SignInRepairRequiresTheDisplayedAction() => RunAsync(async () =>
    {
        using var dir = new TempDir(create: true);
        var startup = new ReviewableStartup();
        using var settings = new SettingsService(dir.File("settings.json"), startupManager: startup);
        using var theme = new ThemeService(settings, () => false, false);
        var window = new MainWindow(settings, theme) { Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            var page = (FrameworkElement)((ContentControl)window.FindName("PageContent")).Content;
            var button = (Button)page.FindName("RepairStartupButton");
            Assert.True(button.IsVisible);
            Assert.False(startup.IsStartupEnabled());
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.True(startup.IsStartupEnabled());
            Assert.False(button.IsVisible);
            startup.IntroduceAnotherEntry();
            using var peer = new SettingsService(settings.SettingsPath, startupManager: startup);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            settings.OnSettingsChanged += s => { if (s.ShowNotifications) changed.TrySetResult(); };
            settings.ObserveSharedSettings();
            peer.UpdateSettings(s => s.ShowNotifications = true);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Idle();
            Assert.True(button.IsVisible);
        }
        finally { window.Close(); }
    });

    private sealed class ReviewableStartup : IStartupManager
    {
        private StartupRepair? _repair = new("new-copy", "old-copy", null);
        public void IntroduceAnotherEntry() => _repair = new("new-copy", "other-copy", null);
        public bool IsStartupEnabled() => _repair == null;
        public StartupRepair? GetRepair() => _repair;
        public bool SetStartupEnabled(bool enabled) => throw new InvalidOperationException();
        public Action ApplyChange(bool enabled, StartupRepair? approved)
        {
            Assert.True(enabled);
            Assert.Equal(_repair, approved);
            _repair = null;
            return () => _repair = approved;
        }
    }

    [Fact]
    public Task SliderDragSavesOnlyTheReleasedChoiceAndPreservesCancellation() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, _, service) =>
        {
            var slider = (Slider)page.FindName("timeoutSlider");
            int saves = 0;
            service.OnSettingsChanged += _ => saves++;
            foreach (var cancel in new[] { true, false })
            {
                slider.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                foreach (var value in new[] { 300d, 500d, 700d }) slider.SetCurrentValue(RangeBase.ValueProperty, value);
                Assert.Equal(0, saves);
                slider.RaiseEvent(new DragCompletedEventArgs(0, 0, cancel) { RoutedEvent = Thumb.DragCompletedEvent });
                await Idle();
                Assert.Equal(cancel ? 1000 : 700, service.LoadSettings().HotkeyTimeout.TotalMilliseconds);
            }
            Assert.Equal(1, saves);
        });

    [Fact]
    public Task LeavingShortcutSettingsSavesTheDisplayedDelay() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, _, service) =>
        {
            var slider = Assert.IsType<Slider>(page.FindName("timeoutSlider"));
            slider.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            slider.SetCurrentValue(RangeBase.ValueProperty, 700d);
            Assert.Equal(700d, slider.Value);
            Assert.Equal(1000d, service.LoadSettings().HotkeyTimeout.TotalMilliseconds);
            Window.GetWindow(page)!.Content = null;
            await Idle();
            using var reopened = new SettingsService(service.SettingsPath);
            Assert.Equal(700d, reopened.LoadSettings().HotkeyTimeout.TotalMilliseconds);
        }, prepare: s => s.UpdateSettings(v => v.HotkeyTimeout = TimeSpan.FromMilliseconds(1000)));

    [Fact]
    public Task PressCountDrag_SavesOnlyOnRelease() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, _, service) =>
        {
            var timeout = TimeSpan.FromMilliseconds(750);
            var slider = Assert.IsType<Slider>(page.FindName("pressCountSlider"));
            int saves = 0;
            service.OnSettingsChanged += _ => saves++;
            foreach (var cancel in new[] { true, false })
            {
                Assert.Equal(2, slider.Value);
                slider.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                foreach (var value in new[] { 3d, 4d }) slider.SetCurrentValue(RangeBase.ValueProperty, value);
                Assert.Equal(0, saves);
                slider.RaiseEvent(new DragCompletedEventArgs(0, 0, cancel) { RoutedEvent = Thumb.DragCompletedEvent });
                await Idle();
                using var reopened = new SettingsService(service.SettingsPath);
                var saved = reopened.LoadSettings();
                Assert.Equal(cancel ? 2 : 4, saved.HotkeyPressCount);
                Assert.Equal(timeout, saved.HotkeyTimeout);
                Assert.Equal(cancel ? 0 : 1, saves);
            }
        }, prepare: s => s.UpdateSettings(v => { v.HotkeyPressCount = 2; v.HotkeyTimeout = TimeSpan.FromMilliseconds(750); }));

    [Fact]
    public Task MinimizePreference_Persists_AndControlsTitleBarAndWindowStateWithoutClosing() =>
        WithMainWindowAsync(async (window, settings) =>
        {
            var closed = false;
            window.Closed += (_, _) => closed = true;
            var page = Assert.IsAssignableFrom<FrameworkElement>(((ContentControl)window.FindName("PageContent")).Content);
            var toggle = Assert.IsType<ToggleButton>(page.FindName("MinimizeToTraySwitch"));
            Assert.Null(page.FindName("OpenWindowOnStartupSwitch"));
            Assert.True(toggle.IsChecked);
            var handle = new WindowInteropHelper(window).Handle;
            var minimize = Assert.IsType<Button>(window.FindName("MinimizeButton"));
            toggle.IsChecked = false; await Idle();
            Assert.Contains("\"minimizeToTray\": false", File.ReadAllText(settings.SettingsPath));
            minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.False(closed);
            window.WindowState = WindowState.Normal;
            toggle.IsChecked = true; await Idle();
            minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Assert.False(window.IsVisible);
            Assert.False(closed);
            Assert.Equal(handle, new WindowInteropHelper(window).Handle);
            window.Show(); window.WindowState = WindowState.Normal;
            window.WindowState = WindowState.Minimized; await Idle();
            Assert.False(window.IsVisible);
            Assert.False(closed);
        });
}
