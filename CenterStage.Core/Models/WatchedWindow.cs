namespace CenterStage.Core.Models;

/// <summary>
/// Represents a window being watched during the patient detection pipeline.
/// Includes identity information to prevent handle reuse confusion.
/// </summary>
public class WatchedWindow
{
    /// <summary>
    /// Window handle being watched.
    /// </summary>
    public IntPtr Hwnd { get; init; }

    /// <summary>
    /// Process ID owning the window.
    /// </summary>
    public uint Pid { get; init; }

    /// <summary>
    /// Thread ID that created the window (for handle reuse detection).
    /// </summary>
    public uint ThreadId { get; init; }

    /// <summary>
    /// UTC timestamp when the watch began.
    /// </summary>
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>
    /// Cancellation token source for aborting the watch operation.
    /// </summary>
    public CancellationTokenSource CancellationToken { get; set; } = new();

    /// <summary>
    /// Last time the window was probed for stability.
    /// </summary>
    public DateTime LastProbeAt { get; set; }

    /// <summary>
    /// Number of probe attempts made.
    /// </summary>
    public int ProbeCount { get; set; }
}
