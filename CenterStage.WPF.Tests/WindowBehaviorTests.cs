using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using WindowState = System.Windows.WindowState;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class WindowBehaviorTests
{
    [Fact]
    public Task MinimizePreference_Persists_AndControlsTitleBarAndWindowStateWithoutClosing()
    {
        return WpfTestThread.Run(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                using var settings = new SettingsService(Path.Combine(root, "settings.json"));
                using var theme = new ThemeService(settings, () => false, false);
                var window = new CenterStage.WPF.MainWindow(settings, theme)
                { Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                var closed = false;
                window.Closed += (_, _) => closed = true;
                try
                {
                    window.Show(); await Idle();
                    var page = Assert.IsAssignableFrom<FrameworkElement>(((ContentControl)window.FindName("PageContent")).Content);
                    var toggle = Assert.IsType<ToggleButton>(page.FindName("MinimizeToTraySwitch"));
                    Assert.Null(page.FindName("OpenWindowOnStartupSwitch"));
                    Assert.True(toggle.IsChecked);
                    var handle = new WindowInteropHelper(window).Handle;
                    var minimize = Assert.IsType<Button>(window.FindName("MinimizeButton"));
                    toggle.IsChecked = false; await Idle();
                    Assert.Contains("\"minimizeToTray\": false", File.ReadAllText(Path.Combine(root, "settings.json")));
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
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
}
