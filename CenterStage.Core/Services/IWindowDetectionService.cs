namespace CenterStage.Core.Services;

/// <summary>One conservative application-window policy for automatic and manual placement.</summary>
public interface IWindowDetectionService
{
    /// <summary>Tests independent, visible top-level windows. The dialog option applies only to unowned windows.</summary>
    bool IsEligibleWindow(IntPtr window, bool allowDialogs = true);
}
