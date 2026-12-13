using System.Windows;
using System.Windows.Controls;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class AboutSurfaceTests
{
    [Fact]
    public Task About_ReflectsTheInstalledVersionAndCurrentShortcut_AndScrollsAtMinimumSize() =>
        WithSettingsPageAsync<AboutPage>(async (page, model, _) =>
        {
            var shortcut = Assert.IsType<TextBlock>(page.FindName("AboutShortcut"));
            var version = Assert.IsType<TextBlock>(page.FindName("AboutVersion"));
            Assert.EndsWith(typeof(MainWindow).Assembly.GetName().Version!.ToString(3), version.Text);
            model.Hotkey = "Control"; model.HotkeyPressCount = 4; await Idle();
            Assert.Contains("Control", shortcut.Text); Assert.Contains("4 times", shortcut.Text);
            model.Hotkey = "Shift"; model.HotkeyPressCount = 2; await Idle();
            Assert.Contains("Shift", shortcut.Text); Assert.Contains("2 times", shortcut.Text);
            model.MinimizeToTray = false; await Idle();
            Assert.Contains("taskbar", page.TrayNote.Text);
            model.MinimizeToTray = true; await Idle();
            Assert.Contains("system tray", page.TrayNote.Text);
            var scroll = Assert.IsType<ScrollViewer>(page.FindName("AboutScroll"));
            Assert.True(scroll.ScrollableHeight > 0);
            scroll.ScrollToBottom(); await Idle();
            Assert.True(scroll.VerticalOffset > 0);
            var credit = Assert.IsType<TextBlock>(page.FindName("AboutCredit"));
            var bounds = credit.TransformToAncestor(scroll).TransformBounds(new Rect(credit.RenderSize));
            Assert.InRange(bounds.Bottom, 0, scroll.ViewportHeight + 1);
        }, width: 400, height: 240);
}
