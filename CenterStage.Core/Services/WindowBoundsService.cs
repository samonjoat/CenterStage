using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>Captures outer and visible rectangles together; falls back to the outer rectangle when DWM has no usable frame.</summary>
public sealed class WindowBoundsService : IWindowBoundsService
{
    private readonly ILogger<WindowBoundsService>? _logger;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr window, out RECT rectangle);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RECT rectangle, int size);
    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    public WindowBoundsService(ILogger<WindowBoundsService>? logger = null) => _logger = logger;

    public Rectangle GetWindowBounds(IntPtr windowHandle) =>
        GetWindowFrameBounds(windowHandle)?.VisibleBounds ?? Rectangle.Empty;

    public WindowFrameBounds? GetWindowFrameBounds(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle)) return null;
        if (!GetWindowRect(windowHandle, out var outerRect))
        {
            var error = Marshal.GetLastWin32Error();
            _logger?.LogWarning("Could not get outer window bounds; Win32 error {Error}", error);
            return null;
        }
        var outer = outerRect.ToRectangle();
        if (outer.Width <= 0 || outer.Height <= 0) return null;

        var visible = outer;
        if (DwmGetWindowAttribute(windowHandle, DWMWA_EXTENDED_FRAME_BOUNDS,
            out var frameRect, Marshal.SizeOf<RECT>()) == 0)
        {
            var frame = frameRect.ToRectangle();
            if (frame.Width > 0 && frame.Height > 0) visible = frame;
        }
        return new WindowFrameBounds(outer, visible);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }
}
