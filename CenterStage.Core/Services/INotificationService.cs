namespace CenterStage.Core.Services;

/// <summary>
/// Service for displaying notifications to the user.
/// </summary>
public interface INotificationService
{
    /// <summary>
    /// Shows a notification when a window is successfully centered.
    /// </summary>
    /// <param name="processName">The process name (e.g., "chrome.exe")</param>
    /// <param name="isManual">True if manually triggered, false if auto-centered</param>
    void ShowCenteringSucceededNotification(string processName, bool isManual);

    /// <summary>
    /// Shows a notification when window centering fails.
    /// </summary>
    /// <param name="processName">The process name (e.g., "chrome.exe")</param>
    /// <param name="reason">The reason for failure</param>
    void ShowCenteringFailedNotification(string processName, string reason);
    void ShowCenteringFailedNotification(string processName, CenteringOutcome outcome) =>
        ShowCenteringFailedNotification(processName, outcome.FailureDescription);

    /// <summary>
    /// Shows a notification when the application starts or stops.
    /// </summary>
    /// <param name="isStarting">True when starting, false when stopping</param>
    void ShowApplicationStateNotification(bool isStarting);

    /// <summary>
    /// Gets or sets whether notifications are enabled.
    /// </summary>
    bool NotificationsEnabled { get; set; }
}
