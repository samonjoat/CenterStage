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

    public NotificationService(ILogger<NotificationService>? logger = null) => _logger = logger;

    public void SetNotifyIcon(NotifyIcon? notifyIcon) => _notifyIcon = notifyIcon;

    public void ShowCenteringSucceededNotification(string processName, bool isManual)
    {
        var appName = Settings.ApplicationName.DisplayName(processName);
        ShowBalloon(2000, $"{appName} - Window Centered",
            isManual ? "Window manually centered" : "Window auto-centered", ToolTipIcon.Info, "window centered");
    }

    public void ShowCenteringFailedNotification(string processName, string reason)
    {
        var appName = Settings.ApplicationName.DisplayName(processName);
        ShowBalloon(3000, $"{appName} - Center Failed",
            $"Unable to center window: {reason}", ToolTipIcon.Warning, "centering failed");
    }

    private void ShowBalloon(int timeoutMs, string title, string message, ToolTipIcon icon, string kind)
    {
        if (_notifyIcon == null)
        {
            _logger?.LogDebug("NotifyIcon is null - cannot show {Kind} notification", kind);
            return;
        }
        try
        {
            _notifyIcon.ShowBalloonTip(timeoutMs, title, message, icon);
            _logger?.LogDebug("Showed {Kind} notification: {Title}", kind, title);
        }
        catch (Exception ex) { _logger?.LogError(ex, "Error showing {Kind} notification", kind); }
    }
}
