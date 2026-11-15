using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using WindowState = System.Windows.WindowState;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class FixedWindowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MainWindow_Stays720By560_AndRejectsMaximizeThroughAllExposedRoutes(bool maximize)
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
                    window.Show(); await Idle();
                    if (maximize)
                    {
                        // The old custom title/caption action could enter an unsupported
                        // maximized state despite ResizeMode=CanMinimize.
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
                        Assert.Equal(720, window.MinWidth); Assert.Equal(720, window.MaxWidth);
                        Assert.Equal(560, window.MinHeight); Assert.Equal(560, window.MaxHeight);
                        window.Width = 1000; window.Height = 800; await Idle();
                        Assert.Equal(720, window.ActualWidth); Assert.Equal(560, window.ActualHeight);
                        window.Width = 400; window.Height = 300; await Idle();
                        Assert.Equal(720, window.ActualWidth); Assert.Equal(560, window.ActualHeight);
                    }
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(IntPtr window);
}
