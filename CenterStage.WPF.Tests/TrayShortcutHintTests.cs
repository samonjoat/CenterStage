using System.IO;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class TrayShortcutHintTests
{
    [Fact]
    public Task TrayOpenSettingsRestoresExistingGeneralWindow() => WpfTestThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.");
        static IEnumerable<MainWindow> Windows() => System.Windows.Application.Current.Windows.OfType<MainWindow>();
        var previous = Windows().ToHashSet();
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var logger = new DebugFileLogger(NullLoggerFactory.Instance, new DebugLogOptions { DirectoryPath = root.FullName });
            using var services = new ServiceCollection().AddSingleton<ISettingsService>(settings)
                .AddSingleton<IThemeService>(theme).AddSingleton<IDebugFileLogger>(logger)
                .AddSingleton<CenterStage.Core.Monitoring.IWindowMonitor>(new SettingsViewModelTests.DetectionMonitor()).BuildServiceProvider();
            using var tray = new SystemTrayManager(settings, services);
            MainWindow OwnedWindow() => Assert.Single(Windows().Except(previous));
            try
            {
                tray.ShowSettingsWindow(navigateToGeneral: true);
                var window = OwnedWindow();
                var content = (System.Windows.Controls.ContentControl)window.FindName("PageContent");
                ((System.Windows.Controls.Button)window.FindName("ExclusionsNavButton")).RaiseEvent(
                    new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Assert.IsType<Views.ExclusionsPage>(content.Content);
                window.WindowState = System.Windows.WindowState.Minimized;
                tray.ShowSettingsWindow(navigateToGeneral: true);
                Assert.Same(window, OwnedWindow());
                Assert.True(window.IsVisible);
                Assert.Equal(System.Windows.WindowState.Normal, window.WindowState);
                Assert.IsType<Views.GeneralSettingsPage>(content.Content);
            }
            finally { foreach (var window in Windows().Except(previous).ToArray()) window.Close(); }
        }
        finally { root.Delete(true); }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TrayOpenAfterCloseCreatesNewGeneralWindow() => WpfTestThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.");
        static IEnumerable<MainWindow> Windows() => System.Windows.Application.Current.Windows.OfType<MainWindow>();
        var previous = Windows().ToHashSet();
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var logger = new DebugFileLogger(NullLoggerFactory.Instance, new DebugLogOptions { DirectoryPath = root.FullName });
            using var services = new ServiceCollection().AddSingleton<ISettingsService>(settings)
                .AddSingleton<IThemeService>(theme).AddSingleton<IDebugFileLogger>(logger)
                .AddSingleton<CenterStage.Core.Monitoring.IWindowMonitor>(new SettingsViewModelTests.DetectionMonitor()).BuildServiceProvider();
            using var tray = new SystemTrayManager(settings, services);
            try
            {
                tray.ShowSettingsWindow(navigateToGeneral: true);
                var original = Assert.Single(Windows().Except(previous));
                original.Close();
                tray.ShowSettingsWindow(navigateToGeneral: true);
                var reopened = Assert.Single(Windows().Except(previous));
                Assert.NotSame(original, reopened);
                Assert.True(reopened.IsVisible);
                var content = (System.Windows.Controls.ContentControl)reopened.FindName("PageContent");
                Assert.IsType<Views.GeneralSettingsPage>(content.Content);
            }
            finally { foreach (var window in Windows().Except(previous).ToArray()) window.Close(); }
        }
        finally { root.Delete(true); }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TrayRefreshTargetsEnabledCommand() => WpfTestThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.");
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            settings.UpdateSettings(s => s.IsEnabled = false);
            using var logger = new DebugFileLogger(NullLoggerFactory.Instance, new DebugLogOptions { DirectoryPath = root.FullName });
            using var services = new ServiceCollection().AddSingleton<IDebugFileLogger>(logger).BuildServiceProvider();
            using var tray = new SystemTrayManager(settings, services, new ThemeDispatcherSubscriptionTests.ThemeStub());
            tray.Initialize();
            var menu = Assert.IsType<System.Windows.Forms.ContextMenuStrip>(tray.NotificationIcon?.ContextMenuStrip);
            var enabled = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(i => i.Text == "Enabled");
            var other = new System.Windows.Forms.ToolStripMenuItem("Other command");
            menu.Items.Insert(0, other);

            settings.UpdateSettings(s => s.IsEnabled = true);
            Assert.True(enabled.Checked);
            Assert.False(other.Checked);
        }
        finally { root.Delete(true); }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TrayHintTracksSettingsWithoutEnabledChange() => WpfTestThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.");
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            using var logger = new DebugFileLogger(NullLoggerFactory.Instance, new DebugLogOptions { DirectoryPath = root.FullName });
            using var services = new ServiceCollection().AddSingleton<IDebugFileLogger>(logger).BuildServiceProvider();
            using var tray = new SystemTrayManager(settings, services, new ThemeDispatcherSubscriptionTests.ThemeStub());
            tray.Initialize();
            var notification = Assert.IsType<System.Windows.Forms.NotifyIcon>(tray.NotificationIcon);
            var original = Assert.IsType<System.Drawing.Icon>(notification.Icon);
            Assert.Contains("Shift 3 times", notification.Text);

            settings.UpdateSettings(s => s.Hotkey = "Control");
            Assert.Contains("Control 3 times", notification.Text);
            Assert.Same(original, notification.Icon);
            settings.UpdateSettings(s => s.HotkeyPressCount = 4);
            Assert.Contains("Control 4 times", notification.Text);
            Assert.Same(original, notification.Icon);

            settings.UpdateSettings(s => s.IsEnabled = false);
            Assert.Equal("CenterStage - Disabled", notification.Text);
        }
        finally { root.Delete(true); }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);
}
