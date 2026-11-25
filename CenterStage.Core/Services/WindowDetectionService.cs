using System.Runtime.InteropServices;
using System.Text;
using CenterStage.Core.Native;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>Application eligibility, not a promise to reproduce the changing Windows task switcher.</summary>
public sealed class WindowDetectionService : IWindowDetectionService
{
    private const uint Popup = 0x80000000;
    private const uint CaptionOrResizeFrame = 0x00C40000;
    private const uint AppWindowOrModalFrame = 0x00040001;
    private const uint SaveBits = 0x00000800;
    private const string WindowsFormsWindow = "WindowsForms10.Window.";
    private readonly Func<IntPtr, WindowEligibilityFacts?> _read;
    private readonly ILogger<WindowDetectionService>? _logger;

    public WindowDetectionService(ILogger<WindowDetectionService>? logger = null) : this(Read, logger) { }
    internal WindowDetectionService(Func<IntPtr, WindowEligibilityFacts?> read, ILogger<WindowDetectionService>? logger = null)
    { _read = read; _logger = logger; }

    public bool IsEligibleWindow(IntPtr window, bool allowDialogs = true)
    {
        try
        {
            var facts = _read(window);
            if (facts == null || !facts.Visible || facts.Child || facts.Owner != IntPtr.Zero || facts.Cloaked != false ||
                (facts.ExtendedStyle & (0x80u | 0x08000000u)) != 0) return false; // TOOLWINDOW / NOACTIVATE
            if (facts.ClassName == "#32768" || IsWindowsFormsDropDown(facts)) return false;
            if (ShellClasses.Contains(facts.ClassName) || ShellProcesses.Contains(facts.ProcessName)) return false;
            var dialog = facts.ClassName == "#32770" || (facts.ExtendedStyle & 1u) != 0;
            return allowDialogs || !dialog;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not determine window eligibility for {Handle}", window);
            return false;
        }
    }

    // WinForms ToolStripDropDown uses its own generated class, not the native #32768 menu class.
    // Its top-level, borderless, non-taskbar window requests CS_SAVEBITS. Do not apply this
    // toolkit-specific signature to arbitrary popups, ordinary forms, or genuine dialog frames.
    private static bool IsWindowsFormsDropDown(WindowEligibilityFacts facts) =>
        facts.ClassName.StartsWith(WindowsFormsWindow, StringComparison.OrdinalIgnoreCase) &&
        (facts.Style & Popup) != 0 && (facts.Style & CaptionOrResizeFrame) == 0 &&
        (facts.ExtendedStyle & AppWindowOrModalFrame) == 0 && (facts.ClassStyle & SaveBits) != 0;

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow" };
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    { "searchhost.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe", "textinputhost.exe", "dwm.exe" };

    private static WindowEligibilityFacts? Read(IntPtr window)
    {
        if (window == IntPtr.Zero || !NativeMethods.IsWindow(window)) return null;
        var className = new StringBuilder(256);
        if (GetClassNameW(window, className, className.Capacity) == 0) return null;
        var name = className.ToString();
        var style = unchecked((uint)GetWindowLongW(window, -16));
        // One additional native read only for WinForms popup candidates; never query window text or accessibility providers.
        var classStyle = name.StartsWith(WindowsFormsWindow, StringComparison.OrdinalIgnoreCase) && (style & Popup) != 0
            ? GetClassLongW(window, -26) : 0;
        var result = DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int));
        return new(IsWindowVisible(window), (style & 0x40000000) != 0,
            result == 0 ? cloaked != 0 : null, unchecked((uint)GetWindowLongW(window, -20)),
            GetWindow(window, 4), name, NativeMethods.GetProcessName(window), style, classStyle);
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern uint GetClassLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int maximum);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}

internal sealed record WindowEligibilityFacts(bool Visible, bool Child, bool? Cloaked, uint ExtendedStyle,
    IntPtr Owner, string ClassName, string ProcessName, uint Style = 0, uint ClassStyle = 0);
