using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>
/// Simple balloon-tip notification service using system tray.
/// </summary>
public class NotificationService : INotificationService
{
    private readonly ILogger<NotificationService>? _logger;
    private NotifyIcon? _notifyIcon;

    public bool NotificationsEnabled { get; set; } = true;

    public NotificationService(ILogger<NotificationService>? logger = null)
    {
        _logger = logger;
    }

    public void SetNotifyIcon(NotifyIcon? notifyIcon)
    {
        _notifyIcon = notifyIcon;
    }

    public void ShowCenteringSucceededNotification(string processName, bool isManual)
    {
        if (_notifyIcon == null)
        {
            _logger?.LogDebug("NotifyIcon is null - cannot show notification");
            return;
        }

        try
        {
            var appName = Settings.ApplicationName.DisplayName(processName);
            var title = $"{appName} - Window Centered";
            var message = isManual ? "Window manually centered" : "Window auto-centered";
            
            _notifyIcon.ShowBalloonTip(2000, title, message, ToolTipIcon.Info);
            _logger?.LogDebug("Showed centering notification (App: {AppName}, Manual: {IsManual})", appName, isManual);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error showing window centered notification");
        }
    }

    public void ShowCenteringFailedNotification(string processName, string reason)
    {
        if (_notifyIcon == null)
        {
            _logger?.LogDebug("NotifyIcon is null - cannot show failure notification");
            return;
        }

        try
        {
            var appName = Settings.ApplicationName.DisplayName(processName);
            var title = $"{appName} - Center Failed";
            var message = $"Unable to center window: {reason}";
            
            _notifyIcon.ShowBalloonTip(3000, title, message, ToolTipIcon.Warning);
            _logger?.LogDebug("Showed centering failure notification (App: {AppName}, Reason: {Reason})", appName, reason);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error showing centering failed notification");
        }
    }

    public void ShowApplicationStateNotification(bool isStarting)
    {
        if (_notifyIcon == null)
        {
            _logger?.LogDebug("NotifyIcon is null - cannot show application state notification");
            return;
        }

        try
        {
            var title = isStarting ? "CenterStage Started" : "CenterStage Stopped";
            var message = isStarting 
                ? "Press Shift+Shift+Shift to center windows" 
                : "Window centering is now disabled";
            
            var icon = isStarting ? ToolTipIcon.Info : ToolTipIcon.None;
            _notifyIcon.ShowBalloonTip(2000, title, message, icon);
            _logger?.LogDebug("Showed application state notification: {IsStarting}", isStarting);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error showing application state notification");
        }
    }
}
