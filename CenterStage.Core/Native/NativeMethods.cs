using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CenterStage.Core.Native;

/// <summary>Shared native observations; application eligibility belongs to WindowDetectionService.</summary>
public static class NativeMethods
{
    internal static bool TryAcquireMutex(Mutex mutex, uint milliseconds)
    {
        var result = WaitForSingleObject(mutex.SafeWaitHandle, milliseconds);
        return result switch
        {
            0 or 0x80 => true, // Both available and abandoned mutexes grant ownership.
            0x102 => false,
            uint.MaxValue => throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()),
            _ => throw new InvalidOperationException($"Unexpected mutex wait result: 0x{result:X}")
        };
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    public delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    public static Rectangle? GetOuterBounds(IntPtr window) =>
        GetWindowRect(window, out var rect) ? rect.ToRectangle() : null;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool GetWindowRect(IntPtr window, out Rect rect);

    public static string GetProcessName(IntPtr window)
    {
        try
        {
            GetWindowThreadProcessId(window, out var processId);
            var path = GetProcessImagePath(processId);
            return path == null ? string.Empty : Path.GetFileName(path);
        }
        catch { return string.Empty; }
    }

    /// <summary>Reads executable metadata with limited query rights; never requests process memory access.</summary>
    public static string? GetProcessImagePath(uint processId)
    {
        if (processId == 0) return null;
        using var process = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process.IsInvalid) return null;
        var path = new StringBuilder(1024);
        var size = (uint)path.Capacity;
        if (QueryFullProcessImageNameW(process, 0, path, ref size)) return path.ToString();
        if (Marshal.GetLastPInvokeError() != 122) return null; // ERROR_INSUFFICIENT_BUFFER
        path = new StringBuilder(32768);
        size = (uint)path.Capacity;
        return QueryFullProcessImageNameW(process, 0, path, ref size) ? path.ToString() : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder name, ref uint size);
}
