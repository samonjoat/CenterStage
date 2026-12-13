using CenterStage.Core.Settings;

namespace CenterStage.Core.Services;

public sealed record CenteringNotice(string Application, string Detail, bool Failed);

/// <summary>The desktop host owns presentation. No window or tray calls on the centering worker.</summary>
public sealed class NotificationService(Action<CenteringNotice>? present = null) : INotificationService
{
    public void ShowCenteringSucceededNotification(string processName, bool isManual) =>
        present?.Invoke(new(ApplicationName.DisplayName(processName), isManual ? "Manual" : "Automatic", false));

    public void ShowCenteringFailedNotification(string processName, string reason) =>
        present?.Invoke(new(ApplicationName.DisplayName(processName), reason switch
        {
            "TimedOut" => "The window took too long to respond",
            "Failed" => "Windows could not move this window",
            _ => reason
        }, true));
}
