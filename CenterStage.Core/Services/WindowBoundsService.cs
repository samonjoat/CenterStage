using System.Drawing;
using System.Runtime.InteropServices;
using CenterStage.Core.Native;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>Captures outer and visible rectangles together; falls back to the outer rectangle when DWM has no usable frame.</summary>
public sealed class WindowBoundsService : IWindowBoundsService
{
    private readonly ILogger<WindowBoundsService>? _logger;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeMethods.Rect rectangle, int size);

    public WindowBoundsService(ILogger<WindowBoundsService>? logger = null) => _logger = logger;

    public Rectangle GetWindowBounds(IntPtr windowHandle) =>
        GetWindowFrameBounds(windowHandle)?.VisibleBounds ?? Rectangle.Empty;

    public WindowFrameBounds? GetWindowFrameBounds(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !NativeMethods.IsWindow(windowHandle)) return null;
        if (!NativeMethods.GetWindowRect(windowHandle, out var outerRect))
        {
            var error = Marshal.GetLastWin32Error();
            _logger?.LogWarning("Could not get outer window bounds; Win32 error {Error}", error);
            return null;
        }
        var outer = outerRect.ToRectangle();
        if (outer.Width <= 0 || outer.Height <= 0) return null;

        var visible = outer;
        if (DwmGetWindowAttribute(windowHandle, DWMWA_EXTENDED_FRAME_BOUNDS,
            out var frameRect, Marshal.SizeOf<NativeMethods.Rect>()) == 0)
        {
            var frame = frameRect.ToRectangle();
            if (frame.Width > 0 && frame.Height > 0) visible = frame;
        }
        return new WindowFrameBounds(outer, visible);
    }
}
