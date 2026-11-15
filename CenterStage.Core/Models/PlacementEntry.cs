namespace CenterStage.Core.Models;

/// <summary>
/// Represents a normalized rectangle as percentages (0.0-1.0) of monitor work area.
/// DPI-independent storage for window positions.
/// </summary>
public struct NormalizedRect
{
    /// <summary>
    /// Left position as percentage of monitor width (0.0-1.0).
    /// </summary>
    public double Left { get; set; }

    /// <summary>
    /// Top position as percentage of monitor height (0.0-1.0).
    /// </summary>
    public double Top { get; set; }

    /// <summary>
    /// Width as percentage of monitor width (0.0-1.0).
    /// </summary>
    public double Width { get; set; }

    /// <summary>
    /// Height as percentage of monitor height (0.0-1.0).
    /// </summary>
    public double Height { get; set; }

    public bool Equals(NormalizedRect other)
    {
        return Math.Abs(Left - other.Left) < 0.0001 &&
               Math.Abs(Top - other.Top) < 0.0001 &&
               Math.Abs(Width - other.Width) < 0.0001 &&
               Math.Abs(Height - other.Height) < 0.0001;
    }

    public override string ToString()
    {
        return $"L:{Left:P1} T:{Top:P1} W:{Width:P1} H:{Height:P1}";
    }
}

/// <summary>
/// Stores a user-defined window placement with DPI-independent coordinates.
/// </summary>
public class PlacementEntry
{
    /// <summary>
    /// Monitor device name (e.g., "\\.\DISPLAY1").
    /// </summary>
    public string MonitorId { get; set; } = string.Empty;

    /// <summary>
    /// Normalized rectangle (percentages of monitor work area).
    /// </summary>
    public NormalizedRect Rect { get; set; }

    /// <summary>
    /// Timestamp when this placement was captured.
    /// </summary>
    public DateTime Timestamp { get; set; }

    /// <summary>
    /// Window handle associated with this placement (for reference tracking).
    /// Note: IntPtr is a value type, stored directly instead of WeakReference.
    /// </summary>
    public IntPtr Hwnd { get; set; }

    public override string ToString()
    {
        return $"Monitor={MonitorId} Rect={Rect} Age={DateTime.UtcNow - Timestamp:hh\\:mm\\:ss}";
    }
}
