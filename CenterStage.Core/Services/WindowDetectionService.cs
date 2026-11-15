using System.Runtime.InteropServices;
using System.Text;
using CenterStage.Core.Native;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>Application eligibility, not a promise to reproduce the changing Windows task switcher.</summary>
public sealed class WindowDetectionService : IWindowDetectionService
{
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
            if (facts == null || !facts.Visible || facts.Child || facts.Cloaked != false ||
                (facts.ExtendedStyle & (0x80u | 0x08000000u)) != 0) return false; // TOOLWINDOW / NOACTIVATE
            if (ShellClasses.Contains(facts.ClassName) || ShellProcesses.Contains(facts.ProcessName)) return false;
            var dialog = facts.Owner != IntPtr.Zero || facts.ClassName == "#32770" || (facts.ExtendedStyle & 1u) != 0;
            return allowDialogs || !dialog;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not determine window eligibility for {Handle}", window);
            return false;
        }
    }

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow" };
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    { "searchhost.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe", "textinputhost.exe", "dwm.exe" };

    private static WindowEligibilityFacts? Read(IntPtr window)
    {
        if (window == IntPtr.Zero || !NativeMethods.IsWindow(window)) return null;
        var className = new StringBuilder(256);
        if (GetClassNameW(window, className, className.Capacity) == 0) return null;
        var result = DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int));
        return new(IsWindowVisible(window), (GetWindowLongW(window, -16) & 0x40000000) != 0,
            result == 0 ? cloaked != 0 : null, unchecked((uint)GetWindowLongW(window, -20)),
            GetWindow(window, 4), className.ToString(), NativeMethods.GetProcessName(window));
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int maximum);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}

internal sealed record WindowEligibilityFacts(bool Visible, bool Child, bool? Cloaked, uint ExtendedStyle,
    IntPtr Owner, string ClassName, string ProcessName);
