using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class AboutSurfaceTests
{
    [Fact]
    public Task About_ReflectsTheInstalledVersionAndCurrentShortcut_AndScrollsAtMinimumSize()
    {
        return WpfTestThread.Run(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                using var settings = new SettingsService(Path.Combine(root, "settings.json"));
                using var theme = new ThemeService(settings, () => false, false);
                using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
                var page = new AboutPage { DataContext = model };
                var window = new Window { Content = page, Width = 400, Height = 360, Left = -10000, Top = -10000,
                    ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); await Idle();
                    var shortcut = Assert.IsType<TextBlock>(page.FindName("AboutShortcut"));
                    var version = Assert.IsType<TextBlock>(page.FindName("AboutVersion"));
                    Assert.EndsWith(typeof(CenterStage.WPF.MainWindow).Assembly.GetName().Version!.ToString(3), version.Text);
                    model.Hotkey = "Control"; model.HotkeyPressCount = 4; await Idle();
                    Assert.Contains("Control", shortcut.Text); Assert.Contains("4 times", shortcut.Text);
                    model.Hotkey = "Shift"; model.HotkeyPressCount = 2; await Idle();
                    Assert.Contains("Shift", shortcut.Text); Assert.Contains("2 times", shortcut.Text);
                    var scroll = Assert.IsType<ScrollViewer>(page.FindName("AboutScroll"));
                    Assert.True(scroll.ScrollableHeight > 0);
                    scroll.ScrollToBottom(); await Idle();
                    Assert.True(scroll.VerticalOffset > 0);
                    var credit = Assert.IsType<TextBlock>(page.FindName("AboutCredit"));
                    var bounds = credit.TransformToAncestor(scroll).TransformBounds(new Rect(credit.RenderSize));
                    Assert.InRange(bounds.Bottom, 0, scroll.ViewportHeight + 1);
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
}
