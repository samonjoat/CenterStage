namespace CenterStage.Core.Services;

/// <summary>
/// Represents the possible states of a window.
/// </summary>
public enum WindowState
{
    Invalid,
    Normal,
    Minimized,
    Maximized,
    Fullscreen
}

public enum CenteringEligibility { Allowed, Ineligible, Excluded }

/// <summary>
/// Provides window state detection and filtering capabilities.
/// </summary>
public interface IWindowStateService
{
    /// <summary>
    /// Gets the current state of the specified window.
    /// </summary>
    /// <param name="windowHandle">Handle to the window</param>
    /// <returns>The current window state</returns>
    WindowState GetWindowState(IntPtr windowHandle);

    /// <summary>
    /// Determines if a window can be centered based on its current state.
    /// </summary>
    /// <param name="windowHandle">Handle to the window</param>
    /// <param name="isManual">True if this is a manual centering request (hotkey), false for automatic centering</param>
    /// <returns>True if the window can be centered, false otherwise</returns>
    bool CanCenterWindow(IntPtr windowHandle, bool isManual = false);

    /// <summary>Distinguishes deliberate exclusion from a placement failure.</summary>
    CenteringEligibility EvaluateWindow(IntPtr windowHandle, bool isManual = false) =>
        CanCenterWindow(windowHandle, isManual) ? CenteringEligibility.Allowed : CenteringEligibility.Ineligible;

    /// <summary>
    /// Checks if the window is in fullscreen mode.
    /// </summary>
    /// <param name="windowHandle">Handle to the window</param>
    /// <returns>True if the window is fullscreen, false otherwise</returns>
    bool IsFullscreen(IntPtr windowHandle);
}
