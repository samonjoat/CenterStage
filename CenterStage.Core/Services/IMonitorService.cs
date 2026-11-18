using System.Drawing;

namespace CenterStage.Core.Services;

/// <summary>
/// Information about a monitor in the system.
/// </summary>
public class MonitorInfo
{
    public Rectangle Bounds { get; set; }
    public Rectangle WorkArea { get; set; }
    public bool IsPrimary { get; set; }
    public float DpiScaling { get; set; } = 1.0f;
    public string DeviceName { get; set; } = string.Empty;
}

/// <summary>
/// Provides monitor detection and DPI awareness functionality.
/// </summary>
public interface IMonitorService
{
    /// <summary>
    /// Gets monitor information for the monitor containing the specified window.
    /// </summary>
    /// <param name="windowHandle">Handle to the window</param>
    /// <returns>Monitor information, or null if not found</returns>
    MonitorInfo? GetMonitorFromWindow(IntPtr windowHandle);

    /// <summary>
    /// Gets information about all monitors in the system.
    /// </summary>
    /// <returns>Collection of monitor information</returns>
    IEnumerable<MonitorInfo> GetAllMonitors();

    /// <summary>Gets the physical-pixel rectangle enclosing all displays, including gaps between them.</summary>
    Rectangle GetVirtualScreenBounds()
    {
        var displays = GetAllMonitors().Select(monitor => monitor.Bounds)
            .Where(bounds => bounds.Width > 0 && bounds.Height > 0).ToArray();
        return displays.Length == 0 ? Rectangle.Empty : displays.Aggregate(Rectangle.Union);
    }

    /// <summary>
    /// Gets the primary monitor information.
    /// </summary>
    /// <returns>Primary monitor information</returns>
    MonitorInfo GetPrimaryMonitor();
}
