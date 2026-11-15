using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CenterStage.WPF.Services;

internal static class WindowFrameAppearance
{
    public static void Configure(Window window)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) _ = new RoundedFrame(window);
    }

    private sealed class RoundedFrame
    {
        private readonly Window _window;
        private HwndSource? _source;
        private bool _queued, _closed;
        public RoundedFrame(Window window)
        {
            _window = window;
            window.SourceInitialized += Initialized;
            window.Closed += Closed;
        }
        private void Initialized(object? sender, EventArgs e)
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle);
            _source?.AddHook(Message);
            QueueApply();
        }
        private IntPtr Message(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // WindowChrome reapplies its region after native size/DPI changes.
            // Defer until its message handling is complete, without intercepting input.
            if (message == 0x47 && lParam != IntPtr.Zero)
            {
                var position = Marshal.PtrToStructure<WindowPosition>(lParam);
                if ((position.Flags & 1) == 0) QueueApply(); // Ignore NOSIZE, including our own region update.
            }
            else if (message is 0x2E0 or 0x31E) QueueApply();
            return IntPtr.Zero;
        }
        private void QueueApply()
        {
            if (_queued || _closed || _window.Dispatcher.HasShutdownStarted) return;
            _queued = true;
            _window.Dispatcher.BeginInvoke(new Action(() => { _queued = false; if (!_closed) Apply(); }),
                System.Windows.Threading.DispatcherPriority.Render);
        }
        private void Apply()
        {
            var handle = _source?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero || _source!.IsDisposed) return;
            // Keep WindowChrome's maximized working-area mask. Its normal
            // rectangular mask otherwise prevents DWM from rounding this host.
            if (!IsZoomed(handle)) SetWindowRgn(handle, IntPtr.Zero, true);
            var preference = 2; // DWMWCP_ROUND
            var result = DwmSetWindowAttribute(handle, 33, ref preference, sizeof(int));
            if (result < 0) System.Diagnostics.Debug.WriteLine($"Window corner preference was rejected: 0x{result:X8}");
        }
        private void Closed(object? sender, EventArgs e)
        {
            _closed = true;
            _source?.RemoveHook(Message);
            _window.SourceInitialized -= Initialized;
            _window.Closed -= Closed;
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct WindowPosition
    { public IntPtr Window, After; public int X, Y, Width, Height; public uint Flags; }
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(IntPtr window);
}
