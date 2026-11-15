namespace CenterStage.Core.Services;

/// <summary>One conservative application-window policy for automatic and manual placement.</summary>
public interface IWindowDetectionService
{
    /// <summary>Tests visible top-level application windows, optionally including owned/dialog windows.</summary>
    bool IsEligibleWindow(IntPtr window, bool allowDialogs = true);
}
