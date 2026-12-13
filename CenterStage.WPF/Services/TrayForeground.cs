using System.Runtime.InteropServices;
using System.Text;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Native;

namespace CenterStage.WPF.Services;

// Delivered on the tray dispatcher. Keep only one identity, never titles or input.
internal sealed class TrayForeground : IDisposable
{
    private readonly WinEventCallback _callback;
    private readonly IntPtr _hook;
    private WindowIdentity? _last;

    internal TrayForeground()
    {
        _callback = (_, _, window, _, _, _, _) => Observe(window);
        _hook = SetWinEventHook(3, 3, IntPtr.Zero, _callback, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
        if (_hook != IntPtr.Zero) Observe(NativeMethods.GetForegroundWindow());
    }

    private void Observe(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId) return; // Includes the invisible NotifyIcon host.
        var name = new StringBuilder(256);
        if (thread == 0 || GetClassNameW(window, name, name.Capacity) == 0) { _last = null; return; }
        if (name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
            or "TopLevelWindowForOverflowXamlIsland" or "XamlExplorerHostIslandWindow") return;
        _last = new WindowIdentity(window, process, thread);
    }

    internal WindowIdentity? Current()
    {
        if (_hook == IntPtr.Zero) return null;
        Observe(NativeMethods.GetForegroundWindow());
        return _last;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        GC.KeepAlive(_callback);
    }

    private delegate void WinEventCallback(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
        WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int maximum);
}
