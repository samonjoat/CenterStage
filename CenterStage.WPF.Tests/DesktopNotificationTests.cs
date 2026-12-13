using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core.Native;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Services;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Drawing = System.Drawing;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DesktopNotificationTests
{
    private static Drawing.Rectangle TestArea(IntPtr _) => new(-9000, -5000, 1600, 900);

    [Fact]
    public void CornerHonorsNegativeOriginsTaskbarInsetsAndScale()
    {
        var area = new Drawing.Rectangle(-1920, -300, 1860, 1040);
        Assert.Equal(new Drawing.Point(-461, 589), NotificationWindow.Corner(area, new Drawing.Size(380, 130), 1.5));
        Assert.Equal(new Drawing.Point(1602, 916), NotificationWindow.Corner(new Drawing.Rectangle(0, 0, 1920, 1040),
            new Drawing.Size(304, 110), 1));
    }

    [Fact]
    public Task PreviewWorksWithSwitchOffWithoutTakingFocusOrChangingSettings() =>
        WithMainWindowAsync(async (owner, settings) =>
        {
            var page = Assert.IsType<GeneralSettingsPage>(owner.PageContent.Content);
            using var notices = new DesktopNotifications(owner.Dispatcher, settings, () => false, TestArea);
            page.Notifications = notices;
            Assert.False(settings.LoadSettings().ShowNotifications);
            Assert.True(page.PreviewNotification.Focus());
            page.PreviewNotification.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            var window = Assert.IsType<NotificationWindow>(notices.VisibleWindow);
            Assert.True(window.IsVisible);
            Assert.False(window.ShowInTaskbar);
            Assert.False(window.IsActive);
            Assert.True(page.PreviewNotification.IsKeyboardFocused);
            Assert.Equal("Test notification", window.Heading.Text);
            var bounds = NativeMethods.GetOuterBounds(new WindowInteropHelper(window).Handle);
            Assert.True(TestArea(default).Contains(bounds!.Value), $"Actual bounds: {bounds}");
            var expected = NotificationWindow.Corner(TestArea(default), bounds.Value.Size, VisualTreeHelper.GetDpi(window).DpiScaleX);
            Assert.Equal(expected, bounds.Value.Location);
            Assert.False(settings.LoadSettings().ShowNotifications);
            window.DismissButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(notices.VisibleWindow);
            Assert.True(page.PreviewNotification.IsKeyboardFocused);
        }, showActivated: true);

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task BurstUsesOneWindowAndRespectsSilenceAndDisable(string theme) => RunAsync(async token =>
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("prefs.json"));
        var allow = true;
        using var presenter = new DesktopNotifications(Dispatcher.CurrentDispatcher, settings, () => allow, TestArea);
        var service = new NotificationService(presenter.Post);
        service.ShowCenteringSucceededNotification("msedge.exe", false);
        await Idle();
        Assert.Null(presenter.VisibleWindow);
        settings.UpdateSettings(s => s.ShowNotifications = true);
        await Task.Run(() => service.ShowCenteringSucceededNotification("msedge.exe", false), token);
        await Idle();
        var window = Assert.IsType<NotificationWindow>(presenter.VisibleWindow);
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        await Idle();
        Assert.Equal("Microsoft Edge · Automatic", window.Description.Text);
        Assert.Equal("Window centered", window.Heading.Text);
        Assert.NotEqual(((SolidColorBrush)window.Card.Background).Color, ((SolidColorBrush)window.Heading.Foreground).Color);
        AppDialogTests.Capture(window.Card, theme + "-Notification");
        service.ShowCenteringSucceededNotification("notepad.exe", true);
        service.ShowCenteringFailedNotification("notepad.exe", "Access denied");
        await Idle();
        Assert.Same(window, presenter.VisibleWindow);
        Assert.Equal("2 centered · 1 failed", window.Heading.Text);
        Assert.Contains("Notepad · Access denied", window.Description.Text);
        settings.UpdateSettings(s => s.ShowNotifications = false);
        Assert.Null(presenter.VisibleWindow);
        settings.UpdateSettings(s => s.ShowNotifications = true);
        allow = false;
        service.ShowCenteringSucceededNotification("notepad.exe", true);
        await Idle();
        Assert.Null(presenter.VisibleWindow);
        allow = true;
        service.ShowCenteringFailedNotification("notepad.exe", "Access denied");
        await Idle();
        var failure = Assert.IsType<NotificationWindow>(presenter.VisibleWindow);
        Assert.Equal("Couldn’t center window", failure.Heading.Text);
        Assert.Equal("Notepad · Access denied", failure.Description.Text);
        failure.Resources.MergedDictionaries.Add(window.Resources.MergedDictionaries.Last());
        await Idle();
        AppDialogTests.Capture(failure.Card, theme + "-Failure");
        service.ShowCenteringSucceededNotification("notepad.exe", true);
        presenter.Dispose();
        await Idle();
        Assert.Null(presenter.VisibleWindow);
    });

    [Fact]
    public Task NotificationExpiresWithoutUserInput() => RunAsync(async token =>
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("prefs.json"));
        settings.UpdateSettings(s => s.ShowNotifications = true);
        using var presenter = new DesktopNotifications(Dispatcher.CurrentDispatcher, settings, () => true, TestArea, TimeSpan.FromMilliseconds(180));
        presenter.Post(new CenteringNotice("Test", "Manual", false));
        await Idle();
        var notice = Assert.IsType<NotificationWindow>(presenter.VisibleWindow);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        notice.Closed += (_, _) => closed.TrySetResult();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(3), token);
        Assert.Null(presenter.VisibleWindow);
    });
}
