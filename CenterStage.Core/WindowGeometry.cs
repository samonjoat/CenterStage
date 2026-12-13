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
        if (windowSize.Width <= 0 || windowSize.Height <= 0)
            throw new ArgumentException("Window size must be positive", nameof(windowSize));
        if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
            throw new ArgumentException("Monitor bounds must be positive", nameof(monitorBounds));

        // An oversized window cannot fit: anchor that axis to the work-area origin
        // so its title bar/left-side controls remain reachable without resizing it.
        var x = monitorBounds.X + Math.Max(0, (monitorBounds.Width - windowSize.Width) / 2);
        var y = monitorBounds.Y + Math.Max(0, (monitorBounds.Height - windowSize.Height) / 2);

        return new Point(x, y);
    }
}
