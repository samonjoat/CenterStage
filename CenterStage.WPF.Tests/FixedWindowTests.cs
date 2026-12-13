using System.Runtime.InteropServices;
using System.Windows.Interop;
using static CenterStage.WPF.Tests.WpfTestHost;
using WindowState = System.Windows.WindowState;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class FixedWindowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MainWindow_Stays544By372_AndRejectsMaximizeThroughAllExposedRoutes(bool maximize) =>
        WithMainWindowAsync(async (window, _) =>
        {
            if (maximize)
            {
                window.WindowState = WindowState.Maximized; await Idle();
                Assert.Equal(WindowState.Normal, window.WindowState);
                var handle = new WindowInteropHelper(window).Handle;
                Assert.False(IsZoomed(handle));
                SendMessageW(handle, 0x112, new IntPtr(0xF030), IntPtr.Zero);
                await Idle();
                Assert.Equal(WindowState.Normal, window.WindowState);
                Assert.False(IsZoomed(handle));
                Assert.Null(window.FindName("MaximizeButton"));
            }
            else
            {
                Assert.Equal(544, window.MinWidth); Assert.Equal(544, window.MaxWidth);
                Assert.Equal(372, window.MinHeight); Assert.Equal(372, window.MaxHeight);
                window.Width = 1000; window.Height = 800; await Idle();
                Assert.Equal(544, window.ActualWidth); Assert.Equal(372, window.ActualHeight);
                window.Width = 400; window.Height = 300; await Idle();
                Assert.Equal(544, window.ActualWidth); Assert.Equal(372, window.ActualHeight);
            }
        });

    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(IntPtr window);
}
