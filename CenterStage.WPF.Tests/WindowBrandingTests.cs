using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class WindowBrandingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Window_UsesSharedBrandingBeforeItsName_AndRequestsNativeRoundedCorners(bool checkCorners) =>
        WithMainWindowAsync(async (window, _) =>
        {
            if (checkCorners)
            {
                Assert.False(window.AllowsTransparency);
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    Assert.Equal(0, DwmGetWindowAttribute(handle, 33, out var preference, sizeof(int)));
                    Assert.Equal(2, preference);
                    var region = CreateRectRgn(0, 0, 0, 0);
                    try
                    {
                        Assert.Equal(0, GetWindowRgn(handle, region));
                        window.WindowState = System.Windows.WindowState.Minimized;
                        window.WindowState = System.Windows.WindowState.Normal;
                        window.Show(); await Idle();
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
                ((Button)window.FindName("AboutNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Idle();
                var page = (FrameworkElement)((ContentControl)window.FindName("PageContent")).Content;
                Assert.Same(image.Source, Assert.IsType<Image>(page.FindName("AboutAppIcon")).Source);
            }
        });

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
}
