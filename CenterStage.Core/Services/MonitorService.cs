using System.Drawing;
using System.Runtime.InteropServices;
using CenterStage.Core.Native;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>
/// Provides monitor detection and per-monitor DPI awareness.
/// </summary>
public class MonitorService : IMonitorService
{
    private readonly ILogger<MonitorService>? _logger;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public NativeMethods.Rect rcMonitor;
        public NativeMethods.Rect rcWork;
        public uint dwFlags;
    }

    public MonitorService(ILogger<MonitorService>? logger = null) => _logger = logger;

    public MonitorInfo? GetMonitorFromWindow(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !NativeMethods.IsWindow(windowHandle))
        {
            _logger?.LogDebug("Invalid window handle: {Handle}", windowHandle);
            return null;
        }

        try
        {
            var hMonitor = MonitorFromWindow(windowHandle, MONITOR_DEFAULTTONEAREST);
            if (hMonitor == IntPtr.Zero)
            {
                _logger?.LogWarning("Could not find monitor for window {Handle}", windowHandle);
                return null;
            }

            return GetMonitorInfo(hMonitor);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error getting monitor for window {Handle}", windowHandle);
            return null;
        }
    }

    public IEnumerable<MonitorInfo> GetAllMonitors()
    {
        var monitors = new List<MonitorInfo>();
        
        try
        {
            // Use System.Windows.Forms.Screen as it's the most reliable cross-platform approach
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var monitorInfo = ConvertScreenToMonitorInfo(screen);
                if (monitorInfo != null)
                    monitors.Add(monitorInfo);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error enumerating monitors");
        }

        return monitors;
    }

    // Win32 virtual-screen metrics avoid enumerating displays and querying each display's DPI
    // on every window observation. Program establishes PerMonitorV2 before native window work.
    public Rectangle GetVirtualScreenBounds() => System.Windows.Forms.SystemInformation.VirtualScreen;

    private MonitorInfo? GetMonitorInfo(IntPtr hMonitor)
    {
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(hMonitor, ref info))
        {
            _logger?.LogWarning("Failed to get monitor info for handle {Handle}", hMonitor);
            return null;
        }

        var dpiScaling = GetDpiScaling(hMonitor);
        var isPrimary = (info.dwFlags & 1) != 0; // MONITORINFOF_PRIMARY = 1

        return new MonitorInfo
        {
            Bounds = info.rcMonitor.ToRectangle(),
            WorkArea = info.rcWork.ToRectangle(),
            IsPrimary = isPrimary,
            DpiScaling = dpiScaling
        };
    }

    private MonitorInfo? ConvertScreenToMonitorInfo(System.Windows.Forms.Screen screen)
    {
        try
        {
            return new MonitorInfo
            {
                Bounds = screen.Bounds,
                WorkArea = screen.WorkingArea,
                IsPrimary = screen.Primary,
                DpiScaling = 1.0f, // Will be updated by GetDpiScaling if available
                DeviceName = screen.DeviceName
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error converting screen to monitor info");
            return null;
        }
    }

    private float GetDpiScaling(IntPtr hMonitor)
    {
        try
        {
            if (GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0)
            {
                // Standard DPI is 96, so scaling = actual DPI / 96
                return dpiX / 96.0f;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogTrace(ex, "Could not get DPI for monitor {Monitor}", hMonitor);
        }

        return 1.0f; // Default to 100% scaling
    }
}
