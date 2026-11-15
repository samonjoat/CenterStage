namespace CenterStage.Core.Hooks;

/// <summary>
/// Provides low-level keyboard hook functionality for detecting system-wide key events.
/// </summary>
public interface IKeyboardHook : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether the keyboard hook is currently installed.
    /// </summary>
    bool IsHookInstalled { get; }

    /// <summary>
    /// Installs the low-level keyboard hook.
    /// </summary>
    /// <returns>True if the hook was installed successfully, false otherwise</returns>
    bool InstallHook();

    /// <summary>
    /// Uninstalls the keyboard hook.
    /// </summary>
    /// <returns>True if the hook was uninstalled successfully, false otherwise</returns>
    bool UninstallHook();

    /// <summary>
    /// Occurs when a keyboard event is detected by the hook.
    /// </summary>
    /// <remarks>
    /// Parameters: virtualKeyCode, wParam, lParam
    /// </remarks>
    event Action<int, IntPtr, IntPtr> KeyboardEvent;
}