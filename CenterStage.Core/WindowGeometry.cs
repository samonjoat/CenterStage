using System.Drawing;

namespace CenterStage.Core;

/// <summary>
/// Provides geometric calculations for window positioning and centering operations.
/// </summary>
public static class WindowGeometry
{
    /// <summary>
    /// Calculates the centered position for a window within a monitor's bounds.
    /// </summary>
    /// <param name="windowSize">The size of the window to center</param>
    /// <param name="monitorBounds">The bounds of the target monitor</param>
    /// <returns>The top-left point where the window should be positioned to be centered</returns>
    /// <exception cref="ArgumentException">Thrown when window size is invalid</exception>
    public static Point CalculateCenter(Size windowSize, Rectangle monitorBounds)
    {
        ValidateInputs(windowSize, monitorBounds);

        // An oversized window cannot fit: anchor that axis to the work-area origin
        // so its title bar/left-side controls remain reachable without resizing it.
        var x = monitorBounds.X + Math.Max(0, (monitorBounds.Width - windowSize.Width) / 2);
        var y = monitorBounds.Y + Math.Max(0, (monitorBounds.Height - windowSize.Height) / 2);

        return new Point(x, y);
    }

    /// <summary>
    /// Converts a logical window size to physical pixels before centering.
    /// Do not use this for DWM/Win32 bounds already captured in physical pixels.
    /// </summary>
    /// <param name="windowSize">The size of the window to center</param>
    /// <param name="monitorBounds">The bounds of the target monitor</param>
    /// <param name="dpiScaling">DPI scaling factor (1.0 = 100%, 1.5 = 150%, etc.)</param>
    /// <returns>The top-left point where the window should be positioned to be centered</returns>
    public static Point CalculateCenterWithDpi(Size windowSize, Rectangle monitorBounds, float dpiScaling)
    {
        ValidateInputs(windowSize, monitorBounds);
        
        if (!float.IsFinite(dpiScaling) || dpiScaling <= 0)
            throw new ArgumentException("DPI scaling must be positive", nameof(dpiScaling));

        // Apply DPI scaling to calculations
        var scaledWindowSize = new Size(
            (int)(windowSize.Width * dpiScaling),
            (int)(windowSize.Height * dpiScaling));

        return CalculateCenter(scaledWindowSize, monitorBounds);
    }

    private static void ValidateInputs(Size windowSize, Rectangle monitorBounds)
    {
        if (windowSize.Width <= 0 || windowSize.Height <= 0)
            throw new ArgumentException("Window size must be positive", nameof(windowSize));

        if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
            throw new ArgumentException("Monitor bounds must be positive", nameof(monitorBounds));
    }
}
