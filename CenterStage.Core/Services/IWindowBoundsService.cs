using System.Drawing;

namespace CenterStage.Core.Services;

/// <summary>
/// Provides reliable window bounds detection using Windows APIs.
/// </summary>
public interface IWindowBoundsService
{
    /// <summary>
    /// Gets the bounds of the specified window.
    /// </summary>
    /// <param name="windowHandle">Handle to the window</param>
    /// <returns>Window bounds rectangle, or Rectangle.Empty if invalid</returns>
    Rectangle GetWindowBounds(IntPtr windowHandle);

    /// <summary>Captures outer and visible bounds in the caller's physical-pixel coordinate context.</summary>
    WindowFrameBounds? GetWindowFrameBounds(IntPtr windowHandle);
}

public readonly record struct WindowFrameBounds(Rectangle OuterBounds, Rectangle VisibleBounds)
{
    public Point GetOuterOrigin(Point visibleOrigin) => new(
        visibleOrigin.X - (VisibleBounds.Left - OuterBounds.Left),
        visibleOrigin.Y - (VisibleBounds.Top - OuterBounds.Top));
}
