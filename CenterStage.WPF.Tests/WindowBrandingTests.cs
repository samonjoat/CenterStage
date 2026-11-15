using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class WindowBrandingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Window_UsesSharedBrandingBeforeItsName_AndRequestsNativeRoundedCorners(bool checkCorners)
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
                try
                {
                    window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    if (checkCorners)
                    {
                        Assert.False(window.AllowsTransparency);
                        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                        {
                            Assert.Equal(0, DwmGetWindowAttribute(new WindowInteropHelper(window).Handle, 33, out var preference, sizeof(int)));
                            Assert.Equal(2, preference);
                            var region = CreateRectRgn(0, 0, 0, 0);
                            try
                            {
                                Assert.Equal(0, GetWindowRgn(new WindowInteropHelper(window).Handle, region));
                                window.WindowState = System.Windows.WindowState.Minimized;
                                window.WindowState = System.Windows.WindowState.Normal;
                                window.Show();
                                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                                Assert.Equal(0, GetWindowRgn(new WindowInteropHelper(window).Handle, region));
                            }
                            finally { DeleteObject(region); }
                        }
                    }
                    else
                    {
                        var image = Assert.IsType<Image>(window.FindName("TitleBarAppIcon"));
                        var title = Assert.IsType<TextBlock>(window.FindName("TitleBarName"));
                        Assert.Same(window.Icon, image.Source);
                        Assert.False(image.IsHitTestVisible);
                        Assert.False(image.Focusable);
                        var surface = (FrameworkElement)window.Content;
                        var i = image.TransformToAncestor(surface).TransformBounds(new Rect(image.RenderSize));
                        var t = title.TransformToAncestor(surface).TransformBounds(new Rect(title.RenderSize));
                        Assert.True(i.Right < t.Left);
                        var about = (Button)window.FindName("AboutNavButton");
                        about.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        var page = (FrameworkElement)((ContentControl)window.FindName("PageContent")).Content;
                        Assert.Same(image.Source, Assert.IsType<Image>(page.FindName("AboutAppIcon")).Source);
                    }
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
}
