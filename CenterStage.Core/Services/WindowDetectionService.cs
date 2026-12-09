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
    private readonly Func<IntPtr, string?, WindowEligibilityFacts?> _read;
    private readonly ILogger<WindowDetectionService>? _logger;

    public WindowDetectionService(ILogger<WindowDetectionService>? logger = null) { _read = Read; _logger = logger; }
    internal WindowDetectionService(Func<IntPtr, WindowEligibilityFacts?> read, ILogger<WindowDetectionService>? logger = null)
    { _read = (window, _) => read(window); _logger = logger; }

    public bool IsEligibleWindow(IntPtr window, bool allowDialogs = true) => IsEligibleWindow(window, allowDialogs, null);

    internal bool IsEligibleWindow(IntPtr window, bool allowDialogs, string? observedProcess)
    {
        try
        {
            var facts = _read(window, observedProcess);
            return ClassifyEligibility(facts, allowDialogs) == "Eligible";
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not determine window eligibility for {Handle}", window);
            return false;
        }
    }

    internal WindowEligibilityFacts? ReadDiagnosticFacts(IntPtr window, string? observedProcess = null)
    {
        try
        {
            var facts = _read(window, observedProcess);
            if (facts == null || facts.ClassStyle != 0 || window == IntPtr.Zero || !NativeMethods.IsWindow(window))
                return facts;
            return facts with { ClassStyle = GetClassLongW(window, -26) };
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Could not read diagnostic facts for 0x{Handle:X}", window.ToInt64());
            return null;
        }
    }

    internal static string ClassifyEligibility(WindowEligibilityFacts? facts, bool allowDialogs)
    {
        if (facts == null) return "FactsUnavailable";
        if (!facts.Visible) return "NotVisible";
        if (facts.Child) return "ChildWindow";
        if (facts.Owner != IntPtr.Zero) return "OwnedWindow";
        if (facts.Cloaked != false) return facts.Cloaked == true ? "Cloaked" : "CloakStateUnknown";
        if ((facts.ExtendedStyle & 0x80u) != 0) return "ToolWindow";
        if ((facts.ExtendedStyle & 0x08000000u) != 0) return "NoActivate";
        if (facts.ClassName == "#32768") return "StandardMenu";
        if (IsWindowsFormsDropDown(facts)) return "WinFormsDropDown";
        if (ShellClasses.Contains(facts.ClassName)) return "ShellClass";
        if (ShellProcesses.Contains(facts.ProcessName)) return "ShellProcess";
        var dialog = facts.ClassName == "#32770" || (facts.ExtendedStyle & 1u) != 0;
        if (dialog && !allowDialogs) return "DialogDisallowed";
        return "Eligible";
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

    private static WindowEligibilityFacts? Read(IntPtr window, string? observedProcess)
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
            GetWindow(window, 4), name, observedProcess ?? NativeMethods.GetProcessName(window), style, classStyle);
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern uint GetClassLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int maximum);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}

internal sealed record WindowEligibilityFacts(bool Visible, bool Child, bool? Cloaked, uint ExtendedStyle,
    IntPtr Owner, string ClassName, string ProcessName, uint Style = 0, uint ClassStyle = 0)
{
    public string FormatDiagnosticSummary() =>
        $"class={ClassName} style=0x{Style:X8} exStyle=0x{ExtendedStyle:X8} clsStyle=0x{ClassStyle:X8} owner=0x{Owner.ToInt64():X} child={Child} cloaked={Cloaked?.ToString() ?? "null"}";
}
