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
    public Task CenterCommandFollowsManualPolicyForTheCapturedWindow() => WpfTestHost.RunAsync(async () =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.");
        var window = new System.Windows.Window { Width = 320, Height = 240, ShowActivated = false,
            ShowInTaskbar = true, Left = -8000, Top = -8000 };
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            var exclusions = new ApplicationExclusionService();
            var detection = new WindowDetectionService();
            var state = new WindowStateService(detection, exclusions, settings);
            using var logger = new DebugFileLogger(NullLoggerFactory.Instance, new DebugLogOptions { DirectoryPath = root.FullName });
            using var services = new ServiceCollection().AddSingleton<IDebugFileLogger>(logger)
                .AddSingleton<IWindowStateService>(state).BuildServiceProvider();
            using var tray = new SystemTrayManager(settings, services, new ThemeDispatcherSubscriptionTests.ThemeStub());
            window.Show();
            await WpfTestHost.Idle();
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            var thread = Core.Native.NativeMethods.GetWindowThreadProcessId(handle, out var pid);
            var target = new Core.Monitoring.WindowIdentity(handle, pid, thread);
            tray.PrepareCenter = () => tray.PrepareTrayCommand(target, identity => () => identity == target);
            tray.Initialize();
            var menu = Assert.IsType<System.Windows.Forms.ContextMenuStrip>(tray.NotificationIcon?.ContextMenuStrip);
            var command = Assert.IsType<System.Windows.Forms.ToolStripMenuItem>(menu.Items["Center"]);
            tray.RefreshMenu();
            Assert.True(command.Enabled);
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            exclusions.AddExclusion(process.ProcessName + ".exe");
            tray.RefreshMenu();
            Assert.False(command.Enabled);
            settings.UpdateSettings(s => s.AllowManualCenteringOfExcludedApps = true);
            tray.RefreshMenu();
            Assert.True(command.Enabled);
            window.WindowState = System.Windows.WindowState.Maximized;
            await WpfTestHost.Idle();
            tray.RefreshMenu();
            Assert.False(command.Enabled);
        }
        finally { window.Close(); root.Delete(true); }
    });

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
            var commands = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
            Assert.Equal(new[] { "CenterStage - Paused", "Resume", "Center Active Window", "Diagnostic Logging", "Open Settings", "Exit" },
                commands.Select(item => item.Text));
            Assert.False(commands[0].Enabled);
            Assert.False(commands[2].Enabled);
            Assert.Equal("Off", commands[3].ShortcutKeyDisplayString);
            var enabled = commands[1];
            var other = new System.Windows.Forms.ToolStripMenuItem("Other command");
            menu.Items.Insert(0, other);

            settings.UpdateSettings(s => s.IsEnabled = true);
            var centered = 0;
            tray.PrepareCenter = () => () => { centered++; return true; };
            tray.RefreshMenu();
            Assert.True(commands[2].Enabled);
            Assert.False(other.Checked);
            menu.Items.Remove(other);
            other.Dispose();
            menu.CreateControl();
            menu.PerformLayout();
            foreach (var theme in new[] { "Light", "Dark", "HighContrast" })
            {
                SystemTrayManager.ApplyContextMenuTheme(menu, theme == "Dark", theme == "HighContrast");
                using var bitmap = new System.Drawing.Bitmap(menu.Width, menu.Height);
                menu.DrawToBitmap(bitmap, new System.Drawing.Rectangle(System.Drawing.Point.Empty, menu.Size));
                if (Environment.GetEnvironmentVariable("CENTERSTAGE_TEST_RENDERS") is { } folder)
                    bitmap.Save(Path.Combine(folder, theme + "-Tray.png"), System.Drawing.Imaging.ImageFormat.Png);
                foreach (var command in commands.Skip(1))
                {
                    var bounds = command.Bounds;
                    var left = bounds.Left + (int)(7 * menu.DeviceDpi / 96d);
                    var width = (int)(18 * menu.DeviceDpi / 96d);
                    var ink = Enumerable.Range(left, width).Sum(x => Enumerable.Range(bounds.Top + 3, bounds.Height - 6)
                        .Count(y => bitmap.GetPixel(x, y).ToArgb() != menu.BackColor.ToArgb()));
                    Assert.True(ink > 8, $"Missing {command.Text} icon in {theme}");
                    if (command.Name == "Logging")
                        Assert.Contains(Enumerable.Range(bounds.Right - 34, 24), x =>
                            Enumerable.Range(bounds.Top + 4, bounds.Height - 8).Any(y =>
                                bitmap.GetPixel(x, y).ToArgb() != menu.BackColor.ToArgb()));
                }
            }
            commands[2].PerformClick();
            Assert.Equal(1, centered);
            tray.PrepareCenter = () => null;
            tray.RefreshMenu();
            Assert.False(commands[2].Enabled);
            Assert.Equal("Pause", enabled.Text);
            Assert.Equal("CenterStage - Active", commands[0].Text);
            enabled.PerformClick();
            Assert.False(settings.LoadSettings().IsEnabled);
            Assert.Equal("Resume", enabled.Text);
            Assert.False(commands[2].Enabled);
            Assert.False(commands[2].Checked);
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
            settings.UpdateSettings(s => s.HotkeyPressCount = 2);
            Assert.Contains("Control 2 times", notification.Text);
            Assert.Same(original, notification.Icon);

            settings.UpdateSettings(s => s.IsEnabled = false);
            Assert.Equal("CenterStage - Paused", notification.Text);
        }
        finally { root.Delete(true); }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);
}
