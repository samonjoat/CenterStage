using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Hooks;

/// <summary>
/// Low-level keyboard hook implementation using SetWindowsHookEx.
/// </summary>
public class KeyboardHook : IKeyboardHook
{
    private readonly ILogger<KeyboardHook>? _logger;
    private IntPtr _hookId = IntPtr.Zero;
    private LowLevelKeyboardProc? _proc;
    private bool _disposed = false;

    // Windows API constants
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    // Delegate for the hook procedure
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public int vkCode;
        public int scanCode;
        public int flags;
        public int time;
        public IntPtr dwExtraInfo;
    }

    public bool IsHookInstalled => _hookId != IntPtr.Zero;
    public event Action<int, IntPtr, IntPtr>? KeyboardEvent;

    public KeyboardHook(ILogger<KeyboardHook>? logger = null)
    {
        _logger = logger;
    }

    public bool InstallHook()
    {
        if (IsHookInstalled)
        {
            _logger?.LogWarning("Hook is already installed");
            return false;
        }

        try
        {
            _proc = HookCallback;
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);

            if (_hookId == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                _logger?.LogError("Failed to install keyboard hook. Win32 Error: {Error}", error);
                return false;
            }

            _logger?.LogInformation("Keyboard hook installed successfully. Hook ID: {HookId}", _hookId);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Exception installing keyboard hook");
            return false;
        }
    }

    public bool UninstallHook()
    {
        if (!IsHookInstalled)
        {
            _logger?.LogWarning("No hook to uninstall");
            return false;
        }

        try
        {
            var result = UnhookWindowsHookEx(_hookId);
            if (result)
            {
                _logger?.LogDebug("Keyboard hook uninstalled successfully. Hook ID: {HookId}", _hookId);
                _hookId = IntPtr.Zero;
                _proc = null;
            }
            else
            {
                var error = Marshal.GetLastWin32Error();
                _logger?.LogError("Failed to uninstall keyboard hook. Error: {Error}", error);
            }
            return result;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Exception uninstalling keyboard hook");
            return false;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Optimize critical path - minimize work in hook callback
        if (nCode < 0)
            return CallNextHookEx(_hookId, nCode, wParam, lParam);

        try
        {
            // Fast path: directly extract vkCode without full struct unmarshaling
            var vkCode = Marshal.ReadInt32(lParam); // First int in KBDLLHOOKSTRUCT is vkCode
            
            // Fire event without Task.Run overhead for better performance
            // Event handlers must be fast (<1ms)
            KeyboardEvent?.Invoke(vkCode, wParam, lParam);
        }
        catch (Exception ex)
        {
            // Minimal logging in critical path
            _logger?.LogError(ex, "Keyboard hook callback failed");
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            if (IsHookInstalled)
            {
                UninstallHook();
            }
            _disposed = true;
        }
        GC.SuppressFinalize(this);
    }

    ~KeyboardHook()
    {
        Dispose();
    }
}
