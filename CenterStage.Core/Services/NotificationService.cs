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
            var appName = GetFriendlyAppName(processName);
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
            var appName = GetFriendlyAppName(processName);
            var title = $"{appName} - Center Failed";
            var message = $"Unable to center window: {GetSimplifiedReason(reason)}";
            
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

    // Friendly app name mappings
    private static readonly Dictionary<string, string> ProcessNameMappings = new()
    {
        { "chrome.exe", "Chrome" },
        { "msedge.exe", "Microsoft Edge" },
        { "firefox.exe", "Firefox" },
        { "code.exe", "Visual Studio Code" },
        { "notepad.exe", "Notepad" },
        { "calc.exe", "Calculator" },
        { "winword.exe", "Microsoft Word" },
        { "excel.exe", "Microsoft Excel" },
        { "powerpnt.exe", "PowerPoint" },
        { "devenv.exe", "Visual Studio" },
        { "explorer.exe", "File Explorer" },
        { "mstsc.exe", "Remote Desktop" },
        { "teams.exe", "Microsoft Teams" },
        { "discord.exe", "Discord" },
        { "slack.exe", "Slack" },
        { "spotify.exe", "Spotify" },
        { "vlc.exe", "VLC Media Player" },
        { "photoshop.exe", "Photoshop" },
        { "cmd.exe", "Command Prompt" },
        { "powershell.exe", "PowerShell" },
        { "pwsh.exe", "PowerShell" }
    };

    private static string GetFriendlyAppName(string processName)
    {
        if (string.IsNullOrEmpty(processName) || processName == "Unknown")
            return "Application";

        var lowerProcessName = processName.ToLowerInvariant();
        if (ProcessNameMappings.TryGetValue(lowerProcessName, out var friendlyName))
        {
            return friendlyName;
        }

        // If no mapping found, try to create a friendly name from the process name
        var nameWithoutExtension = Path.GetFileNameWithoutExtension(processName);
        if (!string.IsNullOrEmpty(nameWithoutExtension))
        {
            // Capitalize first letter
            return char.ToUpper(nameWithoutExtension[0]) + nameWithoutExtension.Substring(1);
        }

        return "Application";
    }

    private static string GetSimplifiedReason(string reason)
    {
        if (string.IsNullOrEmpty(reason))
            return "Unknown error";

        // Simplify common Win32 error messages
        if (reason.Contains("Win32 Error"))
        {
            if (reason.Contains("5"))
                return "Access denied";
            else if (reason.Contains("6"))
                return "Invalid handle";
            else
                return "System error";
        }

        return reason.Length > 30 ? reason[..27] + "..." : reason;
    }

    private static string TruncateTitle(string title)
    {
        if (string.IsNullOrEmpty(title))
            return "Unknown Window";
            
        return title.Length > 50 ? title[..47] + "..." : title;
    }
}
