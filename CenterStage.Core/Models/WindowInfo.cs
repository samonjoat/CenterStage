using System;

namespace CenterStage.Core.Models;

/// <summary>
/// Represents information about a window for Alt-Tab filtering and monitoring.
/// Used by WindowMonitor to track windows and detect new windows for auto-centering.
/// Based on proven implementation from TECHNICAL_DOCUMENTATION.md
/// </summary>
public class WindowInfo
{
    /// <summary>
    /// Window handle (HWND as IntPtr)
    /// </summary>
    public IntPtr Handle { get; set; }

    /// <summary>
    /// Window title text
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Process ID that owns this window
    /// </summary>
    public uint ProcessId { get; set; }

    /// <summary>
    /// Process name (e.g., "chrome.exe")
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>
    /// Whether this window is currently the foreground (active) window
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Timestamp when this window was last activated (for MRU sorting)
    /// </summary>
    public DateTime LastActivated { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Equality based on window handle.
    /// </summary>
    public override bool Equals(object? obj)
    {
        return obj is WindowInfo other && Handle == other.Handle;
    }

    /// <summary>
    /// Hash code based on window handle.
    /// </summary>
    public override int GetHashCode()
    {
        return Handle.GetHashCode();
    }

    /// <summary>
    /// String representation for debugging.
    /// </summary>
    public override string ToString()
    {
        return $"[{ProcessName}] {Title} (PID:{ProcessId}, HWND:0x{Handle:X})";
    }
}
