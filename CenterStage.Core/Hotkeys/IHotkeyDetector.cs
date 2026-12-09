namespace CenterStage.Core.Hotkeys;

/// <summary>
/// Provides hotkey detection functionality for configurable multi-key sequences.
/// </summary>
public interface IHotkeyDetector : IDisposable
{
    /// <summary>
    /// Gets the timeout window for hotkey detection.
    /// </summary>
    TimeSpan Timeout { get; }

    /// <summary>
    /// Sets the timeout for hotkey detection.
    /// </summary>
    /// <param name="timeout">The timeout duration (recommended: 300-800ms)</param>
    void SetTimeout(TimeSpan timeout);

    /// <summary>
    /// Sets the hotkey to detect.
    /// </summary>
    /// <param name="hotkey">The hotkey to detect (e.g., "Shift" or "Control")</param>
    void SetHotkey(string hotkey);

    void Configure(string hotkey, int presses, TimeSpan timeout)
    {
        SetTimeout(timeout);
        SetHotkey(hotkey);
        SetPressCount(presses);
    }

    /// <summary>
    /// Sets the number of key presses required for hotkey detection.
    /// </summary>
    /// <param name="pressCount">The number of presses required (range: 2-5)</param>
    void SetPressCount(int pressCount);

    /// <summary>
    /// Processes a keyboard event to check for hotkey pattern.
    /// </summary>
    /// <param name="vkCode">Virtual key code</param>
    /// <param name="wParam">wParam from hook</param>
    /// <param name="lParam">lParam from hook</param>
    void ProcessKeyEvent(int vkCode, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Occurs synchronously on the recognizing thread. Handlers must capture/queue work and return promptly.
    /// </summary>
    event Action HotkeyDetected;
}
