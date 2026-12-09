using System.Drawing;

namespace CenterStage.Core.Services;

public enum CenteringStatus { Centered, Skipped, Canceled, Failed, Unresponsive, TimedOut }
public readonly record struct CenteringOutcome(CenteringStatus Status, bool Attempted, int NativeError = 0)
{
    public bool Success => Status == CenteringStatus.Centered;
    internal bool IsAccessDenied => Status == CenteringStatus.Failed && NativeError == 5;
    internal bool IsPermanentFailure => Status == CenteringStatus.Failed && NativeError is 5 or 6 or 1400;
    internal string FailureDescription => NativeError switch
    {
        5 => "Access denied",
        6 or 1400 => "Window is no longer available",
        1460 => "Windows timed out waiting for the window",
        0 when Status == CenteringStatus.Unresponsive => "Window is not responding",
        0 => Status.ToString(),
        _ => $"Windows error {NativeError}"
    };
}

/// <summary>
/// Core service for centering windows on their containing monitor.
/// </summary>
public interface ICenteringService : IDisposable
{
    /// <summary>
    /// Centers the currently active/foreground window.
    /// </summary>
    /// <returns>True if the window was successfully centered, false otherwise</returns>
    bool CenterForegroundWindow();

    /// <summary>
    /// Centers the specified window.
    /// </summary>
    /// <param name="windowHandle">Handle to the window to center</param>
    /// <param name="isManual">True if manually triggered, false if auto-centered</param>
    /// <returns>True if the window was successfully centered, false otherwise</returns>
    bool CenterWindow(IntPtr windowHandle, bool isManual = false);

    /// <summary>Rechecks an automatic candidate immediately before the native move.</summary>
    bool CenterWindowWhenValid(IntPtr windowHandle, Func<bool> canMove);

    /// <summary>Separates authorization before issue from lifetime checks while confirming placement.</summary>
    CenteringOutcome CenterWindowGuarded(IntPtr windowHandle, bool isManual, Func<bool> canMove, Func<bool> isActive);

    /// <summary>
    /// Gets the center position for a window of the specified size on the given monitor.
    /// </summary>
    /// <param name="windowSize">Size of the window</param>
    /// <param name="monitorBounds">Bounds of the target monitor</param>
    /// <returns>The calculated center position</returns>
    Point GetCenterPosition(Size windowSize, Rectangle monitorBounds);

    /// <summary>
    /// Gets statistics about centering operations.
    /// </summary>
    CenteringStatistics GetStats();

    /// <summary>
    /// Resets all statistics to zero/default values and persists the change.
    /// Fires StatisticsChanged event to update UI.
    /// </summary>
    void ResetStats();

    /// <summary>
    /// Event fired whenever statistics change (after each centering operation).
    /// Enables real-time UI updates without polling.
    /// </summary>
    event EventHandler? StatisticsChanged;
}
